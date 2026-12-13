using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// What happens to auctions with time (#215): closing, the ending-soon notice and the deadlines of a deal. Only
/// <c>AuctionCloseJob</c> calls it, with no current user, so its notifications name their actor explicitly. Each auction
/// or deal is decided by its own conditional update, so two instances of the job never close one twice; a failure is
/// logged with its id and the batch goes on.
/// </summary>
public sealed class AuctionCloser(
    AppDbContext db,
    INotificationService notificationService,
    IOptions<AuctionOptions> auctionOptions,
    TimeProvider timeProvider,
    ILogger<AuctionCloser> logger) : IAuctionCloser
{
    /// <summary>The most auctions or deals one step handles in a run; the rest wait for the next run.</summary>
    internal const int BatchSize = 100;

    private AuctionOptions Options => auctionOptions.Value;

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<int> CloseEndedAsync(CancellationToken cancellationToken)
    {
        var now = Now;
        var auctionIds = await db.Auctions
            .Where(a => !a.IsDeleted && a.Status == AuctionStatus.Active && a.EndsAt <= now)
            .OrderBy(a => a.EndsAt)
            .ThenBy(a => a.Id)
            .Select(a => a.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        return await EachAsync(auctionIds, "close auction", id => CloseAsync(id, now, cancellationToken));
    }

    public async Task<int> SendEndingSoonAsync(CancellationToken cancellationToken)
    {
        var now = Now;
        var soon = now + Options.EndingSoon;
        var auctionIds = await EndingSoon(now, soon)
            .OrderBy(a => a.EndsAt)
            .ThenBy(a => a.Id)
            .Select(a => a.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        return await EachAsync(auctionIds, "send the ending-soon notice of auction", id => SendEndingSoonAsync(id, now, soon, cancellationToken));
    }

    public async Task<int> ExpireDecisionsAsync(CancellationToken cancellationToken)
    {
        var now = Now;

        var offerIds = await db.AuctionDeals
            .Where(d => !d.IsDeleted && d.Status == AuctionDealStatus.Offered && d.AnswerDueAt <= now)
            .OrderBy(d => d.AnswerDueAt)
            .ThenBy(d => d.Id)
            .Select(d => d.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var expired = await EachAsync(offerIds, "expire the lot offer of deal", id => ExpireOfferAsync(id, now, cancellationToken));

        var decisionIds = await db.AuctionDeals
            .Where(AuctionQueries.DealAwaitingSeller)
            .Where(d => d.SellerDecisionDueAt <= now)
            .OrderBy(d => d.SellerDecisionDueAt)
            .ThenBy(d => d.Id)
            .Select(d => d.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var released = await EachAsync(decisionIds, "expire the seller's decision on deal", id => ExpireDecisionAsync(id, now, cancellationToken));

        return expired + released;
    }

    /// <summary>
    /// Sold to the leader when the reserve is met or there is none; otherwise unsold, and the bottles go back. Each is a
    /// conditional update on a running auction whose end has passed: a closer that finds it closed already changes and
    /// sends nothing.
    /// </summary>
    private async Task<bool> CloseAsync(Guid auctionId, DateTime now, CancellationToken cancellationToken)
    {
        Guid? winnerId = null;

        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            var ended = db.Auctions
                .Where(a => a.Id == auctionId && !a.IsDeleted && a.Status == AuctionStatus.Active && a.EndsAt <= now);

            var sold = await ended
                .Where(a => a.LeadingBidderId != null && (a.ReservePrice == null || a.CurrentPrice >= a.ReservePrice))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(a => a.Status, AuctionStatus.Sold)
                    .SetProperty(a => a.EndedAt, now)
                    .SetProperty(a => a.UpdatedAt, now), cancellationToken);

            if (sold == 1)
            {
                // Read under the row's lock, after the update: no bid can change a closed auction.
                var winner = await db.Auctions
                    .Where(a => a.Id == auctionId)
                    .Select(a => new { a.LeadingBidderId, a.CurrentPrice })
                    .FirstAsync(cancellationToken);

                winnerId = winner.LeadingBidderId;

                db.AuctionDeals.Add(new AuctionDeal
                {
                    AuctionId = auctionId,
                    BuyerId = winner.LeadingBidderId!.Value,
                    Price = winner.CurrentPrice!.Value,
                    Status = AuctionDealStatus.AwaitingReceipt,
                    AcceptedAt = now,
                    CreatedAt = now,
                    UpdatedAt = now,
                });

                await db.SaveChangesAsync(cancellationToken);
            }
            else
            {
                // The exact opposite of sold, so a bid that slipped in between the two updates cannot be closed unsold.
                var unsold = await ended
                    .Where(a => a.LeadingBidderId == null || (a.ReservePrice != null && a.CurrentPrice < a.ReservePrice))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(a => a.Status, AuctionStatus.Unsold)
                        .SetProperty(a => a.EndedAt, now)
                        .SetProperty(a => a.UpdatedAt, now), cancellationToken);

                if (unsold == 0)
                    return false;

                await AuctionService.FreeBottlesAsync(db, auctionId, now, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        var auction = await SellerAndTitleAsync(auctionId, cancellationToken);

        var bidderIds = await db.AuctionBids
            .Where(b => b.AuctionId == auctionId && !b.IsDeleted)
            .Select(b => b.BidderId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (winnerId is Guid winnerOfTheLot)
        {
            await notificationService.CreateBulkAsActorAsync(auction.SellerId, [winnerOfTheLot], NotificationType.AuctionWon, auctionId, auction.Title, cancellationToken);
            bidderIds.Remove(winnerOfTheLot);
        }

        await notificationService.CreateBulkAsActorAsync(auction.SellerId, bidderIds, NotificationType.AuctionLost, auctionId, auction.Title, cancellationToken);
        await notificationService.CreateSystemAsync(auction.SellerId, NotificationType.AuctionEnded, auctionId, auction.Title, cancellationToken);

        return true;
    }

    private async Task<bool> SendEndingSoonAsync(Guid auctionId, DateTime now, DateTime soon, CancellationToken cancellationToken)
    {
        // Once per auction: a late bid that moves the end does not send it again.
        var marked = await EndingSoon(now, soon)
            .Where(a => a.Id == auctionId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(a => a.EndingSoonSentAt, now)
                .SetProperty(a => a.UpdatedAt, now), cancellationToken);

        if (marked == 0)
            return false;

        var auction = await SellerAndTitleAsync(auctionId, cancellationToken);
        var told = await AuctionService.BiddersAndWatchersAsync(db, auctionId, cancellationToken);

        await notificationService.CreateBulkAsActorAsync(auction.SellerId, told, NotificationType.AuctionEndingSoon, auctionId, auction.Title, cancellationToken);

        return true;
    }

    /// <summary>A next bidder who did not answer in time let the offer pass; the seller decides again.</summary>
    private async Task<bool> ExpireOfferAsync(Guid dealId, DateTime now, CancellationToken cancellationToken)
    {
        DateTime? decisionDueAt = now + Options.Decision;

        var expired = await db.AuctionDeals
            .Where(d => d.Id == dealId && !d.IsDeleted && d.Status == AuctionDealStatus.Offered && d.AnswerDueAt <= now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.Status, AuctionDealStatus.Expired)
                .SetProperty(d => d.SellerDecisionDueAt, decisionDueAt)
                .SetProperty(d => d.UpdatedAt, now), cancellationToken);

        if (expired == 0)
            return false;

        var deal = await db.AuctionDeals
            .Where(d => d.Id == dealId)
            .Select(d => new { d.AuctionId, d.BuyerId, d.Auction.SellerId, d.Auction.Title })
            .FirstAsync(cancellationToken);

        await notificationService.CreateBulkAsActorAsync(deal.BuyerId, [deal.SellerId], NotificationType.AuctionLotOfferAnswered, deal.AuctionId, deal.Title, cancellationToken);

        return true;
    }

    /// <summary>A seller who did not decide in time gets the bottles back, as if they had released them.</summary>
    private async Task<bool> ExpireDecisionAsync(Guid dealId, DateTime now, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var decided = await db.AuctionDeals
            .Where(d => d.Id == dealId)
            .Where(AuctionQueries.DealAwaitingSeller)
            .Where(d => d.SellerDecisionDueAt <= now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.SellerDecidedAt, now)
                .SetProperty(d => d.UpdatedAt, now), cancellationToken);

        if (decided == 0)
            return false;

        var deal = await db.AuctionDeals
            .Where(d => d.Id == dealId)
            .Select(d => new { d.AuctionId, d.Auction.SellerId, d.Auction.Title })
            .FirstAsync(cancellationToken);

        await AuctionService.FreeBottlesAsync(db, deal.AuctionId, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await notificationService.CreateSystemAsync(deal.SellerId, NotificationType.AuctionEnded, deal.AuctionId, deal.Title, cancellationToken);

        return true;
    }

    private IQueryable<Auction> EndingSoon(DateTime now, DateTime soon) =>
        db.Auctions.Where(a => !a.IsDeleted && a.Status == AuctionStatus.Active && a.EndingSoonSentAt == null
            && a.EndsAt > now && a.EndsAt <= soon);

    private async Task<(Guid SellerId, string Title)> SellerAndTitleAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        var auction = await db.Auctions
            .Where(a => a.Id == auctionId)
            .Select(a => new { a.SellerId, a.Title })
            .FirstAsync(cancellationToken);

        return (auction.SellerId, auction.Title);
    }

    /// <summary>
    /// Handles each id on its own: a failure is logged with the id, what it left in the context is dropped, and the
    /// others go on. A cancelled run stops at once.
    /// </summary>
    /// <returns>How many it changed.</returns>
    private async Task<int> EachAsync(List<Guid> ids, string step, Func<Guid, Task<bool>> handle)
    {
        var changed = 0;

        foreach (var id in ids)
        {
            try
            {
                if (await handle(id))
                    changed++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Could not {Step} {Id}; the others go on.", step, id);
                db.ChangeTracker.Clear();
            }
        }

        return changed;
    }
}
