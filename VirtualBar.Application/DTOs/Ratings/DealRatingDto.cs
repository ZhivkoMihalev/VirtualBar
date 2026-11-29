using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.DTOs.Ratings;

/// <summary>One side's rating of the other after a deal (#128).</summary>
public sealed class DealRatingDto
{
    public Guid Id { get; set; }

    public Guid OfferId { get; set; }

    public Guid RaterId { get; set; }

    public string RaterDisplayName { get; set; } = string.Empty;

    public string? RaterAvatarUrl { get; set; }

    public Guid RatedUserId { get; set; }

    /// <summary>The rated collector's side in the deal.</summary>
    public DealRole RatedAs { get; set; }

    public int Stars { get; set; }

    public string? Comment { get; set; }

    /// <summary>True when the buyer confirmed receiving the bottle, false when one side cancelled the deal.</summary>
    public bool DealCompleted { get; set; }

    /// <summary>
    /// Whether others see it: the other side has rated the deal too, or the rating window has closed. Until then only
    /// its rater sees it, and only then can the rater still change it.
    /// </summary>
    public bool IsShown { get; set; }

    public DateTime CreatedAt { get; set; }
}
