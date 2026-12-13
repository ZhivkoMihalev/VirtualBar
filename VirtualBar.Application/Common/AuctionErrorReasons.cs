namespace VirtualBar.Application.Common;

/// <summary>
/// The <see cref="Result{T}.Reason"/> values the auction endpoints send (#215). They are part of the API contract: the
/// frontend recognises them to show a translated message, so never rename one.
/// </summary>
public static class AuctionErrorReasons
{
    /// <summary>A bottle of the lot is no longer free: another deal or auction reserved it first.</summary>
    public const string NoBottleLeft = "NoBottleLeft";

    /// <summary>
    /// The bid is below the next minimum: <c>400</c> when the decorator saw it, <c>409</c> with the fresh auction when
    /// another bid raised the price first.
    /// </summary>
    public const string BidTooLow = "BidTooLow";

    /// <summary>The auction is no longer running: it ended, was cancelled, or its end passed before the job closed it.</summary>
    public const string AuctionEnded = "AuctionEnded";

    /// <summary>The seller already has as many running auctions as <c>Auctions:MaxRunningPerSeller</c> allows.</summary>
    public const string TooManyRunning = "TooManyRunning";

    /// <summary>The auction has a bid, so the seller can no longer edit or cancel it.</summary>
    public const string HasBids = "HasBids";

    /// <summary>A bottle of the lot has no photo: a sale needs one (#237). The same value as <see cref="BottleErrorReasons.PhotoRequired"/>.</summary>
    public const string PhotoRequired = BottleErrorReasons.PhotoRequired;
}
