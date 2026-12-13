using VirtualBar.Domain.Enums;

namespace VirtualBar.Domain.Entities;

/// <summary>
/// The sale of an auction's lot to one buyer (#215): the winner first, then each next bidder the seller offers the lot
/// to after a buyer backed out. It walks the steps of an accepted offer: awaiting receipt, then completed or cancelled.
/// </summary>
public sealed class AuctionDeal : BaseEntity
{
    public Guid AuctionId { get; set; }

    public Guid BuyerId { get; set; }

    /// <summary>The buyer's highest bid.</summary>
    public decimal Price { get; set; }

    public AuctionDealStatus Status { get; set; }

    /// <summary>When the seller offered the lot to a next bidder.</summary>
    public DateTime? OfferedAt { get; set; }

    /// <summary>Until when a next bidder may answer the seller's offer.</summary>
    public DateTime? AnswerDueAt { get; set; }

    /// <summary>When the winner won, or the next bidder said yes.</summary>
    public DateTime? AcceptedAt { get; set; }

    /// <summary>When the buyer confirmed receiving the lot.</summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>
    /// Whether the buyer of a completed deal added the lot to their bar, as an offer's (#218). Set to
    /// <see cref="OfferBarChoice.Pending"/> when they confirm receipt; meaningless before that.
    /// </summary>
    public OfferBarChoice BarChoice { get; set; } = OfferBarChoice.Added;

    /// <summary>When one side cancelled while the deal awaited receipt.</summary>
    public DateTime? CancelledAt { get; set; }

    /// <summary>The buyer cancelled: the seller may offer the lot to the next bidder.</summary>
    public bool CancelledByBuyer { get; set; }

    /// <summary>Until when the seller may offer the lot to the next bidder, after this deal's buyer backed out or said no.</summary>
    public DateTime? SellerDecisionDueAt { get; set; }

    /// <summary>When the seller decided what follows this deal: the next bidder offered, or the lot released.</summary>
    public DateTime? SellerDecidedAt { get; set; }

    public Auction Auction { get; set; } = null!;

    public AppUser Buyer { get; set; } = null!;
}
