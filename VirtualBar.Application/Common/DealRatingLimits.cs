using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.Common;

/// <summary>The bounds of the ratings buyer and seller give each other after a deal (#128).</summary>
public static class DealRatingLimits
{
    /// <summary>How long after a deal ends each side may rate it. A rating shows at the latest when it closes.</summary>
    public static readonly TimeSpan RatingWindow = TimeSpan.FromDays(14);

    public const int MinStars = 1;

    public const int MaxStars = 5;

    public const int MaxCommentLength = 500;

    public const int DefaultPageSize = 10;

    public const int MaxPageSize = 50;

    /// <summary>A deeper page is an expensive OFFSET and never a real reader.</summary>
    public const int MaxPage = 1000;

    /// <summary>
    /// When the rating window of a deal closes: <see cref="RatingWindow"/> after the buyer confirmed receipt
    /// (<see cref="OfferStatus.Accepted"/>) or one side cancelled (<see cref="OfferStatus.Cancelled"/>). Null for an offer
    /// that has not ended, and for one accepted before #130, which has no <c>CompletedAt</c> to count from.
    /// </summary>
    public static DateTime? RatingClosesAt(OfferStatus status, DateTime? completedAt, DateTime? cancelledAt) =>
        status switch
        {
            OfferStatus.Accepted => completedAt + RatingWindow,
            OfferStatus.Cancelled => cancelledAt + RatingWindow,
            _ => null,
        };
}
