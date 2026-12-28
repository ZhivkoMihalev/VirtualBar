using VirtualBar.Application.DTOs.Ratings;
using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.DTOs.Bottles;

public sealed class BottleDto
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string Name { get; set; } = string.Empty;

    public Guid? DistilleryId { get; set; }

    public string? DistilleryName { get; set; }

    public Guid? ProductId { get; set; }

    public string? Region { get; set; }

    public string? Country { get; set; }

    public SpiritCategory Category { get; set; }

    public int? Age { get; set; }

    public int? VintageYear { get; set; }

    public double? AbvPercent { get; set; }

    public int? VolumeMl { get; set; }

    public string? Barcode { get; set; }

    public BottleCondition Condition { get; set; }

    public int Quantity { get; set; } = 1;

    public string? Description { get; set; }

    public bool IsLimited { get; set; }

    public bool IsForSale { get; set; }

    /// <summary>How many of the owned bottles are on sale. Zero when the entry is not listed.</summary>
    public int ForSaleQuantity { get; set; }

    /// <summary>How many of the owned bottles are reserved for buyers until they confirm receipt (#130).</summary>
    public int ReservedQuantity { get; set; }

    public decimal? AskingPrice { get; set; }

    public string? Currency { get; set; }

    public int LikesCount { get; set; }

    public int CommentsCount { get; set; }

    public double? AverageScore { get; set; }

    public int ReviewsCount { get; set; }

    public string UserDisplayName { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public List<BottleImageDto> Images { get; set; } = [];

    /// <summary>
    /// The running auction whose lot holds bottles of this entry (#215), for everyone, since auctions are public; null
    /// when none does. An entry in more than one auction names one of them.
    /// </summary>
    public Guid? AuctionId { get; set; }

    /// <summary>
    /// The seller of the completed deal this bottle came from: an accepted offer (#130) or a won auction (#215); null for a
    /// bottle added by hand, and for a caller who is not logged in (#261).
    /// </summary>
    public Guid? AcquiredFromUserId { get; set; }

    public string? AcquiredFromDisplayName { get; set; }

    /// <summary>
    /// The owner's shown deal ratings in short (#128), on the marketplace only, which is for logged-in collectors; null
    /// elsewhere and for an owner with no shown rating.
    /// </summary>
    public RatingSummaryDto? OwnerRating { get; set; }

    /// <summary>
    /// The brand of the catalog product the bottle is linked to, falling back to the product's non-deleted distillery,
    /// as the catalog shows it. The marketplace's card names the bottle with it (#205), and so does the form that starts
    /// an auction (#259). Filled by the reads of bottles; null in the answer to adding or editing one, for an unlinked
    /// bottle and for a deleted product.
    /// </summary>
    public string? ProductBrand { get; set; }
}
