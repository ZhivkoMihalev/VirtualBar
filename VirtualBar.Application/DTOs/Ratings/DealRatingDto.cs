using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.DTOs.Ratings;

/// <summary>One side's rating of the other after a deal (#128).</summary>
public sealed class DealRatingDto
{
    public Guid Id { get; set; }

    /// <summary>What the deal was (#215): an offer or an auction's lot.</summary>
    public DealKind Kind { get; set; }

    /// <summary>The offer of the deal; null for an auction deal.</summary>
    public Guid? OfferId { get; set; }

    /// <summary>The auction deal (#215); null for an offer.</summary>
    public Guid? AuctionDealId { get; set; }

    /// <summary>The auction of an auction deal, which its page is about; null for an offer.</summary>
    public Guid? AuctionId { get; set; }

    /// <summary>What was sold: the bottle's name for an offer, the auction's title for a lot.</summary>
    public string DealTitle { get; set; } = string.Empty;

    public Guid RaterId { get; set; }

    public string RaterDisplayName { get; set; } = string.Empty;

    public string? RaterAvatarUrl { get; set; }

    public Guid RatedUserId { get; set; }

    /// <summary>The rated collector's side in the deal.</summary>
    public DealRole RatedAs { get; set; }

    public int Stars { get; set; }

    public string? Comment { get; set; }

    /// <summary>True when the buyer confirmed receiving the bottle or the lot, false when one side cancelled the deal.</summary>
    public bool DealCompleted { get; set; }

    /// <summary>
    /// Whether others see it: the other side has rated the deal too, or the rating window has closed. Until then only
    /// its rater sees it, and only then can the rater still change it.
    /// </summary>
    public bool IsShown { get; set; }

    public DateTime CreatedAt { get; set; }
}
