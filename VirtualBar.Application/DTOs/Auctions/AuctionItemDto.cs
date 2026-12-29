using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.DTOs.Auctions;

/// <summary>One entry of the seller's bar in a lot, with how many of its bottles the lot holds.</summary>
public sealed class AuctionItemDto
{
    public Guid BottleId { get; set; }

    public string Name { get; set; } = "";

    public Guid? DistilleryId { get; set; }

    public string? DistilleryName { get; set; }

    public Guid? ProductId { get; set; }

    /// <summary>
    /// The brand of the bottle's catalog product (#298), or its live distillery's name; null for an unlinked bottle, one
    /// whose product is deleted, and one whose product has neither.
    /// </summary>
    public string? ProductBrand { get; set; }

    public SpiritCategory Category { get; set; }

    public int? Age { get; set; }

    public int? VintageYear { get; set; }

    public int? VolumeMl { get; set; }

    public BottleCondition Condition { get; set; }

    /// <summary>The bottle's cover: its primary photo, else its first one; null when it has none.</summary>
    public string? CoverImageUrl { get; set; }

    /// <summary>Every photo of the bottle, the cover first, then in gallery order (#237).</summary>
    public List<string> ImageUrls { get; set; } = [];

    public int Quantity { get; set; }
}
