namespace VirtualBar.Application.DTOs.Auctions;

/// <summary>A bid: only the amount, since the database decides it against the auction's current price (#215).</summary>
public sealed class PlaceBidRequest
{
    public decimal Amount { get; set; }
}
