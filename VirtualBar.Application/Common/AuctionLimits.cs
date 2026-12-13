namespace VirtualBar.Application.Common;

/// <summary>The fixed bounds of an auction (#215); the ones an operator may change are in <c>AuctionOptions</c>.</summary>
public static class AuctionLimits
{
    public const int MaxTitleLength = 150;

    public const int MaxDescriptionLength = 2000;
}
