using System.Linq.Expressions;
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
/// The ratings buyer and seller give each other after a deal (#128), an offer or an auction's lot (#215). A rating stays
/// hidden until the other side has rated too or the rating window has closed (<see cref="DealRatingQueries.IsShown"/>).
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

        var rating = NewRating(offer.BuyerId, offer.SellerId, request);
        rating.OfferId = offerId;

        if (!await TrySaveAsync(rating, cancellationToken))
            return Result<DealRatingDto>.Conflict(AlreadyRatedMessage);

        // It never carries the stars: the rating may still be hidden from the very collector it is about.
        await notificationService.CreateAsync(rating.RatedUserId, NotificationType.DealRated, offerId, offer.Bottle.Name, cancellationToken);

        return Result<DealRatingDto>.Ok(await OwnRatingAsync(offerId, cancellationToken));
    }

    public async Task<Result<DealRatingDto>> RateAuctionDealAsync(Guid dealId, RateDealRequest request, CancellationToken cancellationToken)
    {
        var deal = await db.AuctionDeals
            .Where(d => d.Id == dealId)
            .Select(d => new { d.BuyerId, d.Auction.SellerId, d.AuctionId, d.Auction.Title })
            .FirstAsync(cancellationToken);

        var rating = NewRating(deal.BuyerId, deal.SellerId, request);
        rating.AuctionDealId = dealId;

        if (!await TrySaveAsync(rating, cancellationToken))
            return Result<DealRatingDto>.Conflict(AlreadyRatedMessage);

        // As DealRated, never the stars; and as every auction notification, about the auction.
        await notificationService.CreateAsync(rating.RatedUserId, NotificationType.AuctionDealRated, deal.AuctionId, deal.Title, cancellationToken);

        return Result<DealRatingDto>.Ok(await OwnAuctionRatingAsync(dealId, cancellationToken));
    }

    public async Task<Result<DealRatingDto>> UpdateRatingAsync(Guid offerId, RateDealRequest request, CancellationToken cancellationToken)
    {
        await UpdateAsync(r => r.OfferId == offerId, request, cancellationToken);
        return Result<DealRatingDto>.Ok(await OwnRatingAsync(offerId, cancellationToken));
    }

    public async Task<Result<DealRatingDto>> UpdateAuctionDealRatingAsync(Guid dealId, RateDealRequest request, CancellationToken cancellationToken)
    {
        await UpdateAsync(r => r.AuctionDealId == dealId, request, cancellationToken);
        return Result<DealRatingDto>.Ok(await OwnAuctionRatingAsync(dealId, cancellationToken));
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

    /// <summary>The current collector's rating of the other side: the buyer rates the seller, and the seller the buyer.</summary>
    private DealRating NewRating(Guid buyerId, Guid sellerId, RateDealRequest request)
    {
        var raterIsBuyer = buyerId == currentUser.UserId;

        return new DealRating
        {
            RaterId = currentUser.UserId,
            RatedUserId = raterIsBuyer ? sellerId : buyerId,
            RatedAs = raterIsBuyer ? DealRole.Seller : DealRole.Buyer,
            Stars = request.Stars,
            Comment = CommentOf(request),
        };
    }

    /// <summary>Saves a new rating; false when it lost the create race.</summary>
    private async Task<bool> TrySaveAsync(DealRating rating, CancellationToken cancellationToken)
    {
        db.DealRatings.Add(rating);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // A concurrent request slipped past the decorator's pre-check and the filtered unique index (one live
            // rating per side per deal) rejected this insert.
            return false;
        }
    }

    private async Task UpdateAsync(Expression<Func<DealRating, bool>> ofDeal, RateDealRequest request, CancellationToken cancellationToken)
    {
        var rating = await db.DealRatings
            .Where(ofDeal)
            .FirstAsync(r => r.RaterId == currentUser.UserId && !r.IsDeleted, cancellationToken);

        rating.Stars = request.Stars;
        rating.Comment = CommentOf(request);
        rating.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The current collector's rating of the deal, as they see it.</summary>
    private async Task<DealRatingDto> OwnRatingAsync(Guid offerId, CancellationToken cancellationToken)
    {
        var ratings = await DealRatingQueries.OwnRatingsAsync(
            db, currentUser.UserId, [offerId], DateTime.UtcNow, options.Value.RatingWindow, cancellationToken);
        return ratings[offerId];
    }

    /// <summary>The current collector's rating of the auction deal, as they see it.</summary>
    private async Task<DealRatingDto> OwnAuctionRatingAsync(Guid dealId, CancellationToken cancellationToken)
    {
        var ratings = await DealRatingQueries.OwnAuctionRatingsAsync(
            db, currentUser.UserId, [dealId], DateTime.UtcNow, options.Value.RatingWindow, cancellationToken);
        return ratings[dealId];
    }

    /// <summary>The comment trimmed; a blank one is none.</summary>
    private static string? CommentOf(RateDealRequest request) =>
        string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
}
