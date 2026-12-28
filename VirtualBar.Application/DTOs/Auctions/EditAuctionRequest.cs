namespace VirtualBar.Application.DTOs.Auctions;

/// <summary>The seller changes an auction before its first bid (#215); the bottles and the end stay as they are.</summary>
public sealed class EditAuctionRequest
{
    /// <summary>
    /// Required for a lot of more than one bottle; a single bottle's lot is titled by its name when blank, with the brand
    /// for a bottle from the catalog (#259).
    /// </summary>
    public string? Title { get; set; }

    public string? Description { get; set; }

    public decimal StartingPrice { get; set; }

    /// <summary>The seller's own increment; null for the automatic one.</summary>
    public decimal? MinIncrement { get; set; }

    public decimal? ReservePrice { get; set; }
}
