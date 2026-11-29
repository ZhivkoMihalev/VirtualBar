using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Ratings;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// The ratings buyer and seller give each other after a deal (#128). A rating stays hidden until the other side has
/// rated too or the rating window has closed (<see cref="DealRatingQueries.IsShown"/>).
/// </summary>
public sealed class DealRatingService(
    AppDbContext db,
    ICurrentUser currentUser,
    INotificationService notificationService,
    IOptions<DealRatingOptions> options) : IDealRatingService
{
    public const string AlreadyRatedMessage = "You have already rated this deal.";

    public async Task<Result<DealRatingDto>> RateAsync(Guid offerId, RateDealRequest request, CancellationToken cancellationToken)
    {
        var offer = await db.Offers
            .Include(o => o.Bottle)
            .FirstAsync(o => o.Id == offerId, cancellationToken);

        // The buyer rates the seller, and the seller rates the buyer.
        var raterIsBuyer = offer.BuyerId == currentUser.UserId;

        var rating = new DealRating
        {
            OfferId = offerId,
            RaterId = currentUser.UserId,
            RatedUserId = raterIsBuyer ? offer.SellerId : offer.BuyerId,
            RatedAs = raterIsBuyer ? DealRole.Seller : DealRole.Buyer,
            Stars = request.Stars,
            Comment = CommentOf(request),
        };

        db.DealRatings.Add(rating);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Lost the create race: a concurrent request slipped past the decorator's pre-check and the filtered
            // unique index (one live rating per side per deal) rejected this insert.
            return Result<DealRatingDto>.Conflict(AlreadyRatedMessage);
        }

        // It never carries the stars: the rating may still be hidden from the very collector it is about.
        await notificationService.CreateAsync(rating.RatedUserId, NotificationType.DealRated, offerId, offer.Bottle.Name, cancellationToken);

        return Result<DealRatingDto>.Ok(await OwnRatingAsync(offerId, cancellationToken));
    }

    public async Task<Result<DealRatingDto>> UpdateRatingAsync(Guid offerId, RateDealRequest request, CancellationToken cancellationToken)
    {
        var rating = await db.DealRatings
            .FirstAsync(r => r.OfferId == offerId && r.RaterId == currentUser.UserId && !r.IsDeleted, cancellationToken);

        rating.Stars = request.Stars;
        rating.Comment = CommentOf(request);
        rating.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(cancellationToken);

        return Result<DealRatingDto>.Ok(await OwnRatingAsync(offerId, cancellationToken));
    }

    public async Task<Result<UserRatingsDto>> GetUserRatingsAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var shown = DealRatingQueries.Rows(db)
            .Where(r => r.RatedUserId == userId)
            .Where(DealRatingQueries.IsShown(DateTime.UtcNow, options.Value.RatingWindow));

        var counted = await shown
            .Select(r => new { r.RatedAs, r.Stars })
            .ToListAsync(cancellationToken);

        var rows = await shown
            .OrderByDescending(r => r.CreatedAt)
            .ThenBy(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize + 1)
            .ToListAsync(cancellationToken);

        return Result<UserRatingsDto>.Ok(new UserRatingsDto
        {
            Average = counted.Count == 0 ? null : Math.Round(counted.Average(r => r.Stars), 1),
            Count = counted.Count,
            AsSellerCount = counted.Count(r => r.RatedAs == DealRole.Seller),
            AsBuyerCount = counted.Count(r => r.RatedAs == DealRole.Buyer),
            Items = rows.Take(pageSize).Select(r => DealRatingQueries.ToDto(r, isShown: true)).ToList(),
            HasMore = rows.Count > pageSize,
        });
    }

    /// <summary>The current collector's rating of the deal, as they see it.</summary>
    private async Task<DealRatingDto> OwnRatingAsync(Guid offerId, CancellationToken cancellationToken)
    {
        var ratings = await DealRatingQueries.OwnRatingsAsync(
            db, currentUser.UserId, [offerId], options.Value.RatingWindow, cancellationToken);
        return ratings[offerId];
    }

    /// <summary>The comment trimmed; a blank one is none.</summary>
    private static string? CommentOf(RateDealRequest request) =>
        string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
}
