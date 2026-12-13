using VirtualBar.Domain.Enums;

namespace VirtualBar.Domain.Entities;

/// <summary>
/// One side's rating of the other after a deal ended, completed or cancelled (#128). It stays hidden until the other
/// side has rated too or the rating window has closed. The deal is an offer or an auction deal (#215): exactly one of
/// <see cref="OfferId"/> and <see cref="AuctionDealId"/> is set.
/// </summary>
public sealed class DealRating : BaseEntity
{
    public Guid? OfferId { get; set; }

    /// <summary>The auction deal rated (#215), when the deal was not an offer.</summary>
    public Guid? AuctionDealId { get; set; }

    public Guid RaterId { get; set; }

    public Guid RatedUserId { get; set; }

    /// <summary>The rated collector's side in the deal.</summary>
    public DealRole RatedAs { get; set; }

    /// <summary>1 to 5.</summary>
    public int Stars { get; set; }

    public string? Comment { get; set; }

    public Offer? Offer { get; set; }

    public AuctionDeal? AuctionDeal { get; set; }

    public AppUser Rater { get; set; } = null!;

    public AppUser RatedUser { get; set; } = null!;
}
