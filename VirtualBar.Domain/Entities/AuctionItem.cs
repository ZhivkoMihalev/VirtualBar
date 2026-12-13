namespace VirtualBar.Domain.Entities;

/// <summary>
/// The bottles of one of the seller's entries in an auction's lot (#215). Composite key (AuctionId, BottleId); no
/// <see cref="BaseEntity"/>: an item never changes after the start.
/// </summary>
public sealed class AuctionItem
{
    public Guid AuctionId { get; set; }

    public Guid BottleId { get; set; }

    /// <summary>How many bottles of the entry; at least one.</summary>
    public int Quantity { get; set; }

    /// <summary>
    /// The item's place in the lot, from 0, in the order the seller added them. The first item gives the lot its cover,
    /// the title of a single bottle's lot, and the entry the buyer's followers hear about.
    /// </summary>
    public int Position { get; set; }

    public Auction Auction { get; set; } = null!;

    public Bottle Bottle { get; set; } = null!;
}
