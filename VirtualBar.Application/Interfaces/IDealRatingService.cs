using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Ratings;

namespace VirtualBar.Application.Interfaces;

/// <summary>The ratings buyer and seller give each other after a deal (#128): an offer or an auction's lot (#215).</summary>
public interface IDealRatingService
{
    /// <summary>The current collector rates the other side of a deal that ended, within its rating window.</summary>
    Task<Result<DealRatingDto>> RateAsync(Guid offerId, RateDealRequest request, CancellationToken cancellationToken);

    /// <summary>The current collector changes their rating of a deal while it is still hidden.</summary>
    Task<Result<DealRatingDto>> UpdateRatingAsync(Guid offerId, RateDealRequest request, CancellationToken cancellationToken);

    /// <summary>The current collector rates the other side of an auction deal that ended (#215), within its window.</summary>
    Task<Result<DealRatingDto>> RateAuctionDealAsync(Guid dealId, RateDealRequest request, CancellationToken cancellationToken);

    /// <summary>The current collector changes their rating of an auction deal while it is still hidden (#215).</summary>
    Task<Result<DealRatingDto>> UpdateAuctionDealRatingAsync(Guid dealId, RateDealRequest request, CancellationToken cancellationToken);

    /// <summary>A collector's shown ratings: the summary and one page of them, newest first.</summary>
    Task<Result<UserRatingsDto>> GetUserRatingsAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken);
}
