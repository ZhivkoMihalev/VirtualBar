namespace VirtualBar.Application.DTOs.Auctions;

/// <summary>A collector starts an auction for a lot of free bottles of their own bar (#215).</summary>
public sealed class StartAuctionRequest
{
    /// <summary>
    /// Required for a lot of more than one bottle; a single bottle's lot is titled by its name when blank, with the brand
    /// for a bottle from the catalog (#259).
    /// </summary>
    public string? Title { get; set; }

    public string? Description { get; set; }

    public string Currency { get; set; } = "";

    public decimal StartingPrice { get; set; }

    /// <summary>The seller's own increment; null for the automatic one (<c>Auctions:DefaultIncrementPercent</c>).</summary>
    public decimal? MinIncrement { get; set; }

    /// <summary>The hidden reserve: below it nobody wins. Null for none.</summary>
    public decimal? ReservePrice { get; set; }

    /// <summary>One of <c>Auctions:AllowedDurationsDays</c>; null for <c>Auctions:DefaultDurationDays</c>.</summary>
    public int? DurationDays { get; set; }

    public List<AuctionItemRequest> Items { get; set; } = [];

    /// <summary>The seller ticked the legal notice; an auction cannot start without it.</summary>
    public bool AcceptLegalNotice { get; set; }
}
