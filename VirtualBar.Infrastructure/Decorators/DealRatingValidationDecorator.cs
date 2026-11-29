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
/// within its rating window, and a rating changes only while it is hidden.
/// </summary>
public sealed class DealRatingValidationDecorator(
    DealRatingService inner,
    AppDbContext db,
    ICurrentUser currentUser,
    IOptions<DealRatingOptions> options) : IDealRatingService
{
    public async Task<Result<DealRatingDto>> RateAsync(Guid offerId, RateDealRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var invalid = Invalid(request);
        if (invalid is not null)
            return Result<DealRatingDto>.Fail(invalid);

        var offer = await db.Offers.FirstOrDefaultAsync(o => o.Id == offerId && !o.IsDeleted, cancellationToken);
        if (offer is null)
            return Result<DealRatingDto>.NotFound("Offer not found.");

        if (!IsParty(offer))
            return Result<DealRatingDto>.Forbidden("Forbidden.");

        var closesAt = DealRatingLimits.RatingClosesAt(
            offer.Status, offer.CompletedAt, offer.CancelledAt, options.Value.RatingWindow);
        if (closesAt is null)
            return Result<DealRatingDto>.Fail("Only a completed or cancelled deal can be rated.");

        if (DateTime.UtcNow >= closesAt.Value)
            return Result<DealRatingDto>.Fail("The time to rate this deal has passed.");

        var alreadyRated = await db.DealRatings
            .AnyAsync(r => r.OfferId == offerId && r.RaterId == currentUser.UserId && !r.IsDeleted, cancellationToken);

        if (alreadyRated)
            return Result<DealRatingDto>.Conflict(DealRatingService.AlreadyRatedMessage);

        return await inner.RateAsync(offerId, request, cancellationToken);
    }

    public async Task<Result<DealRatingDto>> UpdateRatingAsync(Guid offerId, RateDealRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var invalid = Invalid(request);
        if (invalid is not null)
            return Result<DealRatingDto>.Fail(invalid);

        var offer = await db.Offers.FirstOrDefaultAsync(o => o.Id == offerId && !o.IsDeleted, cancellationToken);
        if (offer is null)
            return Result<DealRatingDto>.NotFound("Offer not found.");

        if (!IsParty(offer))
            return Result<DealRatingDto>.Forbidden("Forbidden.");

        var rated = await db.DealRatings
            .AnyAsync(r => r.OfferId == offerId && r.RaterId == currentUser.UserId && !r.IsDeleted, cancellationToken);

        if (!rated)
            return Result<DealRatingDto>.NotFound("You have not rated this deal.");

        // Once it shows, a rating is final: changing it then would let a collector answer the other side's rating.
        var otherSideRated = await db.DealRatings
            .AnyAsync(r => r.OfferId == offerId && r.RaterId != currentUser.UserId && !r.IsDeleted, cancellationToken);

        var closesAt = DealRatingLimits.RatingClosesAt(
            offer.Status, offer.CompletedAt, offer.CancelledAt, options.Value.RatingWindow);

        if (otherSideRated || closesAt is null || DateTime.UtcNow >= closesAt.Value)
            return Result<DealRatingDto>.Conflict("A rating that already shows cannot be changed.");

        return await inner.UpdateRatingAsync(offerId, request, cancellationToken);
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

    private bool IsParty(Offer offer) => offer.BuyerId == currentUser.UserId || offer.SellerId == currentUser.UserId;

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
