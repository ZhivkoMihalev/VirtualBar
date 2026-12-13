using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Badges;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Common;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Services;

public sealed class BadgeService(
    AppDbContext db,
    ICurrentUser currentUser,
    INotificationService notificationService,
    ILogger<BadgeService> logger) : IBadgeService
{
    public async Task EvaluateAsync(Guid userId, BadgeTrigger trigger, CancellationToken cancellationToken)
    {
        try
        {
            var defs = BadgeCatalog.ForTrigger(trigger);

            var earned = await db.UserBadges
                .Where(b => b.UserId == userId)
                .Select(b => b.Badge)
                .ToListAsync(cancellationToken);

            var missing = defs.Where(d => !earned.Contains(d.Type)).ToList();
            if (missing.Count == 0)
                return;

            var counts = new Dictionary<BadgeCountKind, int>();
            foreach (var countKind in missing.Select(d => d.CountKind).Distinct())
                counts[countKind] = await CountAsync(countKind, userId, cancellationToken);

            foreach (var def in missing)
            {
                if (counts[def.CountKind] < def.Threshold)
                    continue;

                var badge = new UserBadge
                {
                    UserId = userId,
                    Badge = def.Type,
                    AwardedAt = DateTime.UtcNow,
                };

                db.UserBadges.Add(badge);

                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException)
                {
                    db.Entry(badge).State = EntityState.Detached;
                    continue;
                }

                await notificationService.CreateSystemAsync(
                    userId, NotificationType.BadgeEarned, null, def.Type.ToString(), cancellationToken);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Badge evaluation failed for user {UserId} on trigger {Trigger}.", userId, trigger);
        }
    }

    public async Task<Result<List<UserBadgeDto>>> GetUserBadgesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var badges = await db.UserBadges
            .Where(b => b.UserId == userId)
            .OrderByDescending(b => b.AwardedAt)
            .Select(b => new UserBadgeDto
            {
                Badge = b.Badge,
                AwardedAt = b.AwardedAt,
            })
            .ToListAsync(cancellationToken);

        return Result<List<UserBadgeDto>>.Ok(badges);
    }

    public async Task<Result<List<BadgeProgressDto>>> GetMyProgressAsync(CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;

        var earned = await db.UserBadges
            .Where(b => b.UserId == userId)
            .ToDictionaryAsync(b => b.Badge, b => b.AwardedAt, cancellationToken);

        var counts = new Dictionary<BadgeCountKind, int>();
        foreach (var countKind in BadgeCatalog.All.Select(d => d.CountKind).Distinct())
            counts[countKind] = await CountAsync(countKind, userId, cancellationToken);

        var progress = BadgeCatalog.All
            .Select(def =>
            {
                var isEarned = earned.TryGetValue(def.Type, out var awardedAt);

                return new BadgeProgressDto
                {
                    Badge = def.Type,
                    Threshold = def.Threshold,
                    Current = counts[def.CountKind],
                    Earned = isEarned,
                    AwardedAt = isEarned ? awardedAt : null,
                };
            })
            .ToList();

        return Result<List<BadgeProgressDto>>.Ok(progress);
    }

    private Task<int> CountAsync(BadgeCountKind countKind, Guid userId, CancellationToken cancellationToken) =>
        countKind switch
        {
            // Thresholds count physical bottles, so a stack of N counts N times. Existing rows
            // predate Quantity and sit at 1, so no already-earned badge changes meaning.
            BadgeCountKind.Bottles =>
                db.Bottles.Where(b => b.UserId == userId && !b.IsDeleted)
                    .SumAsync(b => b.Quantity, cancellationToken),
            BadgeCountKind.Categories =>
                db.Bottles.Where(b => b.UserId == userId && !b.IsDeleted)
                    .Select(b => b.Category)
                    .Distinct()
                    .CountAsync(cancellationToken),
            BadgeCountKind.LimitedBottles =>
                db.Bottles.Where(b => b.UserId == userId && !b.IsDeleted && b.IsLimited)
                    .SumAsync(b => b.Quantity, cancellationToken),
            BadgeCountKind.LikesReceived =>
                db.BottleLikes.CountAsync(l => l.Bottle.UserId == userId && !l.Bottle.IsDeleted, cancellationToken),
            BadgeCountKind.Followers =>
                db.UserFollows.CountAsync(f => f.FollowedId == userId, cancellationToken),
            // A stack can be listed in part, so a listing counts the bottles actually on offer.
            BadgeCountKind.ActiveListings =>
                db.Bottles.Where(b => b.UserId == userId && !b.IsDeleted && b.IsForSale)
                    .SumAsync(b => b.ForSaleQuantity, cancellationToken),
            // A completed deal is an offer the buyer confirmed or an auction's lot (#215), each once whatever its bottles.
            BadgeCountKind.SalesAccepted => SumAsync(
                () => db.Offers.CountAsync(o => o.SellerId == userId && o.Status == OfferStatus.Accepted && !o.IsDeleted, cancellationToken),
                () => AuctionsSoldAsync(userId, cancellationToken)),
            BadgeCountKind.PurchasesAccepted => SumAsync(
                () => db.Offers.CountAsync(o => o.BuyerId == userId && o.Status == OfferStatus.Accepted && !o.IsDeleted, cancellationToken),
                () => db.AuctionDeals.CountAsync(
                    d => d.BuyerId == userId && d.Status == AuctionDealStatus.Completed && !d.IsDeleted, cancellationToken)),
            BadgeCountKind.AuctionsSold => AuctionsSoldAsync(userId, cancellationToken),
            BadgeCountKind.ApprovedProductRequests =>
                db.ProductRequests.CountAsync(
                    r => r.UserId == userId && r.Status == ProductRequestStatus.Approved && !r.IsDeleted, cancellationToken),
            // A review of the collector's own bottle counts too: it is the same tasting, and the feed shows it (#57, #125).
            BadgeCountKind.ReviewsWritten =>
                db.BottleReviews.CountAsync(r => r.UserId == userId && !r.IsDeleted && !r.Bottle.IsDeleted, cancellationToken),
            _ => Task.FromResult(0),
        };

    /// <summary>The seller's completed auction deals (#215).</summary>
    private Task<int> AuctionsSoldAsync(Guid userId, CancellationToken cancellationToken) =>
        db.AuctionDeals.CountAsync(
            d => d.Auction.SellerId == userId && d.Status == AuctionDealStatus.Completed && !d.IsDeleted, cancellationToken);

    /// <summary>Two counts one after the other: a context runs one query at a time.</summary>
    private static async Task<int> SumAsync(Func<Task<int>> first, Func<Task<int>> second) =>
        await first() + await second();
}
