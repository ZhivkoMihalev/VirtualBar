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

    public SpiritCategory Category { get; set; }

    public int? Age { get; set; }

    public int? VintageYear { get; set; }

    public int? VolumeMl { get; set; }

    public BottleCondition Condition { get; set; }

    public string? CoverImageUrl { get; set; }

    public int Quantity { get; set; }
}
