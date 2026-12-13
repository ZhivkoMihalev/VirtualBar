namespace VirtualBar.Domain.Enums;

/// <summary>
/// Where an auction stands (#215). Append-only: the values are stored as ints, so never reorder or rename a member.
/// </summary>
public enum AuctionStatus
{
    /// <summary>Bids are taken until <c>EndsAt</c>; the lot's bottles are reserved.</summary>
    Active,

    /// <summary>The seller cancelled it before the first bid, or an admin cancelled it; the bottles are freed.</summary>
    Cancelled,

    /// <summary>It ended with no bid, or with the reserve price not met; the bottles are freed.</summary>
    Unsold,

    /// <summary>It ended with a winner. What happens to the lot after that is told by its <c>AuctionDeal</c>s.</summary>
    Sold,
}
