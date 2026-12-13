using VirtualBar.Application.DTOs.Ratings;
using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.DTOs.Auctions;

/// <summary>The sale of a lot to one buyer: the winner, or a next bidder the seller offered it to (#215).</summary>
public sealed class AuctionDealDto
{
    public Guid Id { get; set; }

    public Guid AuctionId { get; set; }

    public Guid BuyerId { get; set; }

    public string BuyerDisplayName { get; set; } = "";

    /// <summary>The buyer's highest bid.</summary>
    public decimal Price { get; set; }

    public string Currency { get; set; } = "";

    public AuctionDealStatus Status { get; set; }

    /// <summary>Whether the buyer of a completed deal added the lot to their bar; see <see cref="OfferBarChoice"/>.</summary>
    public OfferBarChoice BarChoice { get; set; }

    /// <summary>When a next bidder was offered the lot; null for the winner.</summary>
    public DateTime? OfferedAt { get; set; }

    /// <summary>The next bidder's deadline to answer.</summary>
    public DateTime? AnswerDueAt { get; set; }

    public DateTime? AcceptedAt { get; set; }

    public DateTime? CompletedAt { get; set; }

    public DateTime? CancelledAt { get; set; }

    /// <summary>The buyer backed out, which lets the seller offer the lot to the next bidder.</summary>
    public bool CancelledByBuyer { get; set; }

    /// <summary>The seller's deadline after the buyer backed out; null once the seller decided.</summary>
    public DateTime? SellerDecisionDueAt { get; set; }

    /// <summary>When the rating window of a deal that ended closes; null for a deal that has not ended.</summary>
    public DateTime? RatingClosesAt { get; set; }

    /// <summary>The caller's own rating of the deal; null when they have not rated it.</summary>
    public DealRatingDto? MyRating { get; set; }
}
