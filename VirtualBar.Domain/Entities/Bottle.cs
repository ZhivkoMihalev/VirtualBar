using VirtualBar.Domain.Enums;

namespace VirtualBar.Domain.Entities;

public class Bottle : BaseEntity
{
    public Guid UserId { get; set; }

    public AppUser User { get; set; } = null!;

    public string Name { get; set; } = string.Empty;

    public string? Barcode { get; set; }

    public Guid? DistilleryId { get; set; }

    public Distillery? Distillery { get; set; }

    public Guid? ProductId { get; set; }

    public Product? Product { get; set; }

    public string? Region { get; set; }

    public string? Country { get; set; }

    public SpiritCategory Category { get; set; }

    public int? Age { get; set; }

    public int? VintageYear { get; set; }

    public double? AbvPercent { get; set; }

    public int? VolumeMl { get; set; }

    public BottleCondition Condition { get; set; } = BottleCondition.Sealed;

    public int Quantity { get; set; } = 1;

    public string? Description { get; set; }

    public bool IsLimited { get; set; }

    public bool IsForSale { get; set; }

    public int ForSaleQuantity { get; set; }

    /// <summary>
    /// How many of the owned bottles are reserved for buyers whose deal awaits their confirmation of receipt (#130).
    /// Never more than <see cref="Quantity"/>; a reserved bottle is neither free to sell nor to remove.
    /// </summary>
    public int ReservedQuantity { get; set; }

    public decimal? AskingPrice { get; set; }

    public string? Currency { get; set; }

    public DateTime? ForSaleAt { get; set; }

    public int DisplayOrder { get; set; }

    /// <summary>The completed deal this bottle came from, when the buyer confirmed receiving it (#130).</summary>
    public Guid? AcquiredFromOfferId { get; set; }

    public Offer? AcquiredFromOffer { get; set; }

    /// <summary>The completed auction deal this bottle came from, when the buyer confirmed receiving the lot (#215).</summary>
    public Guid? AcquiredFromAuctionDealId { get; set; }

    public AuctionDeal? AcquiredFromAuctionDeal { get; set; }

    public ICollection<BottleImage> Images { get; set; } = [];

    public ICollection<BottleLike> Likes { get; set; } = [];

    public ICollection<BottleComment> Comments { get; set; } = [];

    public ICollection<BottleReview> Reviews { get; set; } = [];
}
