namespace VirtualBar.Domain.Enums;

/// <summary>
/// Where the sale of an auction's lot to one buyer stands (#215): the winner's, or a next bidder's after a buyer backed
/// out. Append-only: the values are stored as ints, so never reorder or rename a member.
/// </summary>
public enum AuctionDealStatus
{
    /// <summary>The seller offered the lot to a next bidder, who has until <c>AnswerDueAt</c> to answer.</summary>
    Offered,

    /// <summary>The buyer won, or said yes to the lot; the bottles stay reserved until they confirm receipt.</summary>
    AwaitingReceipt,

    /// <summary>The buyer confirmed receiving the lot; the bottles left the seller's bar.</summary>
    Completed,

    /// <summary>One side cancelled while the deal awaited receipt.</summary>
    Cancelled,

    /// <summary>The next bidder said no to the lot.</summary>
    Declined,

    /// <summary>The next bidder did not answer before <c>AnswerDueAt</c>.</summary>
    Expired,
}
