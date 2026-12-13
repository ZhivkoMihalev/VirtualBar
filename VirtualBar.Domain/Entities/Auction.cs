using VirtualBar.Domain.Enums;

namespace VirtualBar.Domain.Entities;

/// <summary>
/// A collector's auction of a lot of one or more of their bottles (#215). The bottles are reserved while it runs; the
/// sale of the lot is told by its <see cref="Deals"/>.
/// </summary>
public sealed class Auction : BaseEntity
{
    public Guid SellerId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary><c>EUR</c>, <c>GBP</c> or <c>USD</c>, upper-case.</summary>
    public string Currency { get; set; } = string.Empty;

    public decimal StartingPrice { get; set; }

    /// <summary>The seller's minimum increment; null means the default share of the current price.</summary>
    public decimal? MinIncrement { get; set; }

    /// <summary>Hidden from everyone but the seller: below it nobody wins.</summary>
    public decimal? ReservePrice { get; set; }

    /// <summary>The highest bid; null until the first one.</summary>
    public decimal? CurrentPrice { get; set; }

    /// <summary>The bidder of <see cref="CurrentPrice"/>.</summary>
    public Guid? LeadingBidderId { get; set; }

    /// <summary>How many bids it has, kept with the current price in the bid's own update.</summary>
    public int BidsCount { get; set; }

    public DateTime StartsAt { get; set; }

    /// <summary>When bidding ends; a bid in its last minutes moves it.</summary>
    public DateTime EndsAt { get; set; }

    public AuctionStatus Status { get; set; } = AuctionStatus.Active;

    /// <summary>When the job closed it, sold or unsold.</summary>
    public DateTime? EndedAt { get; set; }

    public DateTime? CancelledAt { get; set; }

    public bool CancelledByAdmin { get; set; }

    /// <summary>When the notice that it ends soon went out; it goes out once.</summary>
    public DateTime? EndingSoonSentAt { get; set; }

    /// <summary>When the seller ticked the legal notice of the start form.</summary>
    public DateTime TermsAcceptedAt { get; set; }

    public AppUser Seller { get; set; } = null!;

    public AppUser? LeadingBidder { get; set; }

    public ICollection<AuctionItem> Items { get; set; } = [];

    public ICollection<AuctionBid> Bids { get; set; } = [];

    public ICollection<AuctionDeal> Deals { get; set; } = [];
}
