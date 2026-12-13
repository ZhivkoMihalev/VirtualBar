using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.Common;

/// <summary>The bounds of the ratings buyer and seller give each other after a deal (#128).</summary>
public static class DealRatingLimits
{
    public const int MinStars = 1;

    public const int MaxStars = 5;

    public const int MaxCommentLength = 500;

    public const int DefaultPageSize = 10;

    public const int MaxPageSize = 50;

    /// <summary>A deeper page is an expensive OFFSET and never a real reader.</summary>
    public const int MaxPage = 1000;

    /// <summary>
    /// When the rating window of a deal closes: <paramref name="window"/> (<c>DealRatings:RatingWindowDays</c>) after the
    /// buyer confirmed receipt (<see cref="OfferStatus.Accepted"/>) or one side cancelled (<see cref="OfferStatus.Cancelled"/>).
    /// Null for an offer that has not ended, and for one accepted before #130, which has no <c>CompletedAt</c> to count
    /// from.
    /// </summary>
    public static DateTime? RatingClosesAt(OfferStatus status, DateTime? completedAt, DateTime? cancelledAt, TimeSpan window) =>
        status switch
        {
            OfferStatus.Accepted => completedAt + window,
            OfferStatus.Cancelled => cancelledAt + window,
            _ => null,
        };

    /// <summary>
    /// When the rating window of an auction deal closes (#215): <paramref name="window"/> after the buyer confirmed receipt
    /// (<see cref="AuctionDealStatus.Completed"/>) or one side cancelled (<see cref="AuctionDealStatus.Cancelled"/>). Null
    /// for a deal that has not ended, and for a lot offered to a next bidder who declined it or let it pass, which is no deal.
    /// </summary>
    public static DateTime? RatingClosesAt(AuctionDealStatus status, DateTime? completedAt, DateTime? cancelledAt, TimeSpan window) =>
        status switch
        {
            AuctionDealStatus.Completed => completedAt + window,
            AuctionDealStatus.Cancelled => cancelledAt + window,
            _ => null,
        };
}
