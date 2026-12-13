namespace VirtualBar.Domain.Entities;

/// <summary>
/// A collector watching an auction (#215), to be told when it ends soon. Composite key (AuctionId, UserId); no
/// <see cref="BaseEntity"/>: unwatching removes the row.
/// </summary>
public sealed class AuctionWatch
{
    public Guid AuctionId { get; set; }

    public Guid UserId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Auction Auction { get; set; } = null!;

    public AppUser User { get; set; } = null!;
}
