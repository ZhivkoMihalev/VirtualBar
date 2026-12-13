using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.DTOs.Auctions;

/// <summary>An auction in a list: the running ones, the caller's Selling and Bidding tabs, the product page (#215).</summary>
public sealed class AuctionCardDto
{
    public Guid Id { get; set; }

    public string Title { get; set; } = "";

    /// <summary>The cover of the first bottle of the lot that has a photo (#237), null when none has.</summary>
    public string? CoverImageUrl { get; set; }

    /// <summary>How many bottles the lot holds, counting each entry's quantity.</summary>
    public int BottlesCount { get; set; }

    public string Currency { get; set; } = "";

    /// <summary>The highest bid, or the starting price before the first bid.</summary>
    public decimal CurrentPrice { get; set; }

    public int BidsCount { get; set; }

    public DateTime EndsAt { get; set; }

    public AuctionStatus Status { get; set; }

    /// <summary>
    /// In the Selling and Bidding lists only: the deal the caller sees on the auction's page, so the tab shows its next
    /// step. Null elsewhere, and when there is none.
    /// </summary>
    public AuctionDealDto? Deal { get; set; }
}
