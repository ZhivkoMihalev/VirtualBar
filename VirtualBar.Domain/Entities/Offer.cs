using VirtualBar.Domain.Enums;

namespace VirtualBar.Domain.Entities;

public sealed class Offer : BaseEntity
{
    public Guid BottleId { get; set; }

    public Guid BuyerId { get; set; }

    public Guid SellerId { get; set; }

    public decimal OfferedPrice { get; set; }

    public string Currency { get; set; } = "";

    public string? Message { get; set; }

    public OfferStatus Status { get; set; } = OfferStatus.Pending;

    public DateTime? RespondedAt { get; set; }

    /// <summary>When the buyer confirmed they received the bottle (#130).</summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>When one side cancelled the deal before the buyer confirmed (#130).</summary>
    public DateTime? CancelledAt { get; set; }

    /// <summary>
    /// Whether the buyer of a completed deal added the bottle to their bar (#218). Set to <see cref="OfferBarChoice.Pending"/>
    /// when they confirm receipt; meaningless before that.
    /// </summary>
    public OfferBarChoice BarChoice { get; set; } = OfferBarChoice.Added;

    public Bottle Bottle { get; set; } = null!;

    public AppUser Buyer { get; set; } = null!;

    public AppUser Seller { get; set; } = null!;
}
