using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Ratings;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Entities;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Infrastructure.Decorators;

/// <summary>
/// The rules of the deal ratings (#128): only the buyer and the seller rate a deal, once each, after it ended and
/// within its rating window, and a rating changes only while it is hidden. The same rules hold for an offer and for an
/// auction's lot (#215).
/// </summary>
public sealed class DealRatingValidationDecorator(
    DealRatingService inner,
    AppDbContext db,
    ICurrentUser currentUser,
    IOptions<DealRatingOptions> options) : IDealRatingService
{
    public const string DealNotFoundMessage = "Deal not found.";

    public const string OfferNotFoundMessage = "Offer not found.";

    /// <summary>The two sides of a deal, and when its rating window closes (null while it has not ended).</summary>
    private sealed record Deal(Guid BuyerId, Guid SellerId, DateTime? RatingClosesAt);

    public async Task<Result<DealRatingDto>> RateAsync(Guid offerId, RateDealRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var error = await RateErrorAsync(request, await OfferAsync(offerId, cancellationToken), OfferNotFoundMessage,
            r => r.OfferId == offerId, cancellationToken);

        return error ?? await inner.RateAsync(offerId, request, cancellationToken);
    }

    public async Task<Result<DealRatingDto>> RateAuctionDealAsync(Guid dealId, RateDealRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var error = await RateErrorAsync(request, await AuctionDealAsync(dealId, cancellationToken), DealNotFoundMessage,
            r => r.AuctionDealId == dealId, cancellationToken);

        return error ?? await inner.RateAuctionDealAsync(dealId, request, cancellationToken);
    }

    public async Task<Result<DealRatingDto>> UpdateRatingAsync(Guid offerId, RateDealRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var error = await UpdateErrorAsync(request, await OfferAsync(offerId, cancellationToken), OfferNotFoundMessage,
            r => r.OfferId == offerId, cancellationToken);

        return error ?? await inner.UpdateRatingAsync(offerId, request, cancellationToken);
    }

    public async Task<Result<DealRatingDto>> UpdateAuctionDealRatingAsync(Guid dealId, RateDealRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var error = await UpdateErrorAsync(request, await AuctionDealAsync(dealId, cancellationToken), DealNotFoundMessage,
            r => r.AuctionDealId == dealId, cancellationToken);

        return error ?? await inner.UpdateAuctionDealRatingAsync(dealId, request, cancellationToken);
    }

    public async Task<Result<UserRatingsDto>> GetUserRatingsAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (page < 1) page = 1;

        if (page > DealRatingLimits.MaxPage)
            return Result<UserRatingsDto>.Fail("Page is out of range.");

        if (pageSize < 1) pageSize = DealRatingLimits.DefaultPageSize;
        if (pageSize > DealRatingLimits.MaxPageSize) pageSize = DealRatingLimits.MaxPageSize;

        var userExists = await db.Users.AnyAsync(u => u.Id == userId, cancellationToken);
        if (!userExists)
            return Result<UserRatingsDto>.NotFound("User not found.");

        return await inner.GetUserRatingsAsync(userId, page, pageSize, cancellationToken);
    }

    /// <summary>Why the current collector cannot rate the deal, or null when they can.</summary>
    private async Task<Result<DealRatingDto>?> RateErrorAsync(
        RateDealRequest request, Deal? deal, string notFound, Expression<Func<DealRating, bool>> ofDeal, CancellationToken cancellationToken)
    {
        if (Invalid(request) is { } invalid)
            return Result<DealRatingDto>.Fail(invalid);

        if (deal is null)
            return Result<DealRatingDto>.NotFound(notFound);

        if (!IsParty(deal))
            return Result<DealRatingDto>.Forbidden("Forbidden.");

        if (deal.RatingClosesAt is not DateTime closesAt)
            return Result<DealRatingDto>.Fail("Only a completed or cancelled deal can be rated.");

        if (DateTime.UtcNow >= closesAt)
            return Result<DealRatingDto>.Fail("The time to rate this deal has passed.");

        var alreadyRated = await db.DealRatings
            .Where(ofDeal)
            .AnyAsync(r => r.RaterId == currentUser.UserId && !r.IsDeleted, cancellationToken);

        return alreadyRated ? Result<DealRatingDto>.Conflict(DealRatingService.AlreadyRatedMessage) : null;
    }

    /// <summary>Why the current collector cannot change their rating of the deal, or null when they can.</summary>
    private async Task<Result<DealRatingDto>?> UpdateErrorAsync(
        RateDealRequest request, Deal? deal, string notFound, Expression<Func<DealRating, bool>> ofDeal, CancellationToken cancellationToken)
    {
        if (Invalid(request) is { } invalid)
            return Result<DealRatingDto>.Fail(invalid);

        if (deal is null)
            return Result<DealRatingDto>.NotFound(notFound);

        if (!IsParty(deal))
            return Result<DealRatingDto>.Forbidden("Forbidden.");

        var rated = await db.DealRatings
            .Where(ofDeal)
            .AnyAsync(r => r.RaterId == currentUser.UserId && !r.IsDeleted, cancellationToken);

        if (!rated)
            return Result<DealRatingDto>.NotFound("You have not rated this deal.");

        // Once it shows, a rating is final: changing it then would let a collector answer the other side's rating.
        var otherSideRated = await db.DealRatings
            .Where(ofDeal)
            .AnyAsync(r => r.RaterId != currentUser.UserId && !r.IsDeleted, cancellationToken);

        if (otherSideRated || deal.RatingClosesAt is not DateTime closesAt || DateTime.UtcNow >= closesAt)
            return Result<DealRatingDto>.Conflict("A rating that already shows cannot be changed.");

        return null;
    }

    private async Task<Deal?> OfferAsync(Guid offerId, CancellationToken cancellationToken)
    {
        var offer = await db.Offers.FirstOrDefaultAsync(o => o.Id == offerId && !o.IsDeleted, cancellationToken);

        return offer is null
            ? null
            : new Deal(offer.BuyerId, offer.SellerId,
                DealRatingLimits.RatingClosesAt(offer.Status, offer.CompletedAt, offer.CancelledAt, options.Value.RatingWindow));
    }

    /// <summary>An auction deal (#215): a completed or cancelled one has ended; offered, declined or expired never ends.</summary>
    private async Task<Deal?> AuctionDealAsync(Guid dealId, CancellationToken cancellationToken)
    {
        var deal = await db.AuctionDeals
            .Where(d => d.Id == dealId && !d.IsDeleted)
            .Select(d => new { d.BuyerId, d.Auction.SellerId, d.Status, d.CompletedAt, d.CancelledAt })
            .FirstOrDefaultAsync(cancellationToken);

        return deal is null
            ? null
            : new Deal(deal.BuyerId, deal.SellerId,
                DealRatingLimits.RatingClosesAt(deal.Status, deal.CompletedAt, deal.CancelledAt, options.Value.RatingWindow));
    }

    private bool IsParty(Deal deal) => deal.BuyerId == currentUser.UserId || deal.SellerId == currentUser.UserId;

    /// <summary>Why the stars or the comment cannot be saved, or null when they can.</summary>
    private static string? Invalid(RateDealRequest request)
    {
        if (request.Stars < DealRatingLimits.MinStars || request.Stars > DealRatingLimits.MaxStars)
            return $"Stars must be between {DealRatingLimits.MinStars} and {DealRatingLimits.MaxStars}.";

        if (request.Comment is { } comment && comment.Trim().Length > DealRatingLimits.MaxCommentLength)
            return $"Comment must be {DealRatingLimits.MaxCommentLength} characters or fewer.";

        return null;
    }
}
