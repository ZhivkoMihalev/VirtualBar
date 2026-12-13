namespace VirtualBar.Application.DTOs.Auctions;

/// <summary>
/// What the seller decides after a buyer backed out, or a next bidder said no or let the offer pass: offer the lot to
/// the next bidder, or take the bottles back.
/// </summary>
public sealed class AuctionSellerDecisionDto
{
    /// <summary>When the bottles go back to the seller's bar if the seller does not decide.</summary>
    public DateTime DueAt { get; set; }

    /// <summary>The next bidder: the highest bidder with no deal on this auction yet; null when none is left.</summary>
    public Guid? NextBidderId { get; set; }

    public int? NextBidderNumber { get; set; }

    public string? NextBidderDisplayName { get; set; }

    /// <summary>The next bidder's highest bid, the price they would be offered.</summary>
    public decimal? NextPrice { get; set; }
}
