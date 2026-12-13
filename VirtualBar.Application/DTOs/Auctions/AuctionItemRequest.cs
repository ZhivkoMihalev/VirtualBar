namespace VirtualBar.Application.DTOs.Auctions;

/// <summary>How many bottles of one of the seller's entries go into the lot.</summary>
public sealed class AuctionItemRequest
{
    public Guid BottleId { get; set; }

    public int Quantity { get; set; }
}
