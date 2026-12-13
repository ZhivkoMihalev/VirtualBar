using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.DTOs.Auctions;

/// <summary>
/// An auction's page (#215), as the caller may see it: the reserve, the bidders' names, every deal and the pending
/// decision for the seller only; a deal for its buyer; the rest for everyone.
/// </summary>
public sealed class AuctionDetailDto
{
    public Guid Id { get; set; }

    public string Title { get; set; } = "";

    public string? Description { get; set; }

    /// <summary>The cover of the first bottle of the lot that has a photo (#237), null when none has.</summary>
    public string? CoverImageUrl { get; set; }

    /// <summary>How many bottles the lot holds, counting each entry's quantity.</summary>
    public int BottlesCount { get; set; }

    public AuctionSellerDto Seller { get; set; } = new();

    public List<AuctionItemDto> Items { get; set; } = [];

    public string Currency { get; set; } = "";

    public decimal StartingPrice { get; set; }

    /// <summary>The highest bid, or the starting price before the first bid.</summary>
    public decimal CurrentPrice { get; set; }

    /// <summary>The increment of the next bid: the seller's own, or the automatic one of the current price.</summary>
    public decimal MinIncrement { get; set; }

    /// <summary>True when the seller set no increment, so it follows the current price.</summary>
    public bool IncrementIsAutomatic { get; set; }

    /// <summary>The lowest bid that is accepted now: the starting price before the first bid.</summary>
    public decimal NextMinimumBid { get; set; }

    /// <summary>Whether the highest bid reached the hidden reserve; null for an auction without one.</summary>
    public bool? ReserveMet { get; set; }

    /// <summary>The hidden reserve, for the seller only.</summary>
    public decimal? ReservePrice { get; set; }

    public int BidsCount { get; set; }

    /// <summary>Every bid, the highest first.</summary>
    public List<AuctionBidDto> Bids { get; set; } = [];

    public DateTime StartsAt { get; set; }

    public DateTime EndsAt { get; set; }

    public AuctionStatus Status { get; set; }

    public DateTime? EndedAt { get; set; }

    public DateTime? CancelledAt { get; set; }

    public bool CancelledByAdmin { get; set; }

    /// <summary>The caller placed the highest bid.</summary>
    public bool IsLeading { get; set; }

    public bool IsWatching { get; set; }

    /// <summary>The caller is the seller and the auction is running without a bid, so it can still change.</summary>
    public bool CanEdit { get; set; }

    /// <summary>The server's clock when the page was read, so the countdown does not depend on the viewer's clock.</summary>
    public DateTime ServerNow { get; set; }

    /// <summary>The caller's deal: their own for a buyer, the latest for the seller; null for anyone else.</summary>
    public AuctionDealDto? Deal { get; set; }

    /// <summary>Every deal of the auction, the latest first, for the seller only, so each ended one can be rated.</summary>
    public List<AuctionDealDto> Deals { get; set; } = [];

    /// <summary>For the seller only: the decision due after a buyer backed out or a next bidder said no; null otherwise.</summary>
    public AuctionSellerDecisionDto? PendingSellerDecision { get; set; }
}
