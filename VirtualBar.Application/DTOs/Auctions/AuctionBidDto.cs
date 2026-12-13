namespace VirtualBar.Application.DTOs.Auctions;

/// <summary>One bid in an auction's history; bidders show as "Наддаващ N" to everyone but the seller.</summary>
public sealed class AuctionBidDto
{
    public decimal Amount { get; set; }

    public DateTime PlacedAt { get; set; }

    /// <summary>The bidder's place in the order of first bids: the first bidder is 1.</summary>
    public int BidderNumber { get; set; }

    /// <summary>The bidder's name, for the seller only.</summary>
    public string? BidderDisplayName { get; set; }

    /// <summary>The caller placed this bid.</summary>
    public bool IsMine { get; set; }
}
