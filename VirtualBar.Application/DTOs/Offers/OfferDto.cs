using VirtualBar.Application.DTOs.Ratings;
using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.DTOs.Offers;

public sealed class OfferDto
{
    public Guid Id { get; set; }

    public Guid BottleId { get; set; }

    public string BottleName { get; set; } = "";

    /// <summary>
    /// The brand of the bottle's catalog product, falling back to the product's non-deleted distillery, so the offers
    /// page and the receipt reminder can name the bottle with it (#287); null for an unlinked bottle and for a deleted
    /// product.
    /// </summary>
    public string? ProductBrand { get; set; }

    public Guid BuyerId { get; set; }

    public string BuyerDisplayName { get; set; } = "";

    public Guid SellerId { get; set; }

    public string SellerDisplayName { get; set; } = "";

    public decimal OfferedPrice { get; set; }

    public string Currency { get; set; } = "";

    public string? Message { get; set; }

    public OfferStatus Status { get; set; }

    public DateTime? RespondedAt { get; set; }

    public DateTime? CompletedAt { get; set; }

    public DateTime? CancelledAt { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Whether the buyer of a completed deal added the bottle to their bar (#218); see <see cref="OfferBarChoice"/>.</summary>
    public OfferBarChoice BarChoice { get; set; }

    /// <summary>
    /// When the rating window of a deal that ended closes (#128): 14 days after receipt or cancellation. Null for an offer
    /// that has not ended, and for one accepted before #130.
    /// </summary>
    public DateTime? RatingClosesAt { get; set; }

    /// <summary>The current collector's own rating of the deal, in the offers lists only; null when they have not rated it.</summary>
    public DealRatingDto? MyRating { get; set; }
}
