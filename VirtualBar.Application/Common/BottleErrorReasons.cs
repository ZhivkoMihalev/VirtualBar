namespace VirtualBar.Application.Common;

/// <summary>
/// The <see cref="Result{T}.Reason"/> values the bottle endpoints send. They are part of the API contract: the frontend
/// recognises them to show a translated message, so never rename one.
/// </summary>
public static class BottleErrorReasons
{
    /// <summary>
    /// A sale needs a photo of the bottle (#237): listing a bottle without one is refused, and so is removing the last
    /// photo of a bottle for sale or on a running auction. <see cref="AuctionErrorReasons.PhotoRequired"/> is the same
    /// value.
    /// </summary>
    public const string PhotoRequired = "PhotoRequired";
}
