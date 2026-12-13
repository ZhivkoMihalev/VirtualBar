namespace VirtualBar.Domain.Entities;

/// <summary>A bid on an auction (#215). Bids are binding: never edited or deleted.</summary>
public sealed class AuctionBid : BaseEntity
{
    public Guid AuctionId { get; set; }

    public Guid BidderId { get; set; }

    public decimal Amount { get; set; }

    public DateTime PlacedAt { get; set; }

    public Auction Auction { get; set; } = null!;

    public AppUser Bidder { get; set; } = null!;
}
