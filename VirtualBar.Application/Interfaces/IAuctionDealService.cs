using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Auctions;

namespace VirtualBar.Application.Interfaces;

/// <summary>
/// The sale of an auction's lot (#215): the buyer confirms receipt and adds the lot to their bar, either side cancels,
/// and after a buyer backs out the seller offers the lot to the next bidder. Each answers the auction's fresh page.
/// </summary>
public interface IAuctionDealService
{
    /// <summary>The buyer confirms receiving the lot: the bottles leave the seller's bar and wait hidden for the buyer.</summary>
    Task<Result<AuctionDetailDto>> ConfirmReceiptAsync(Guid dealId, CancellationToken cancellationToken);

    /// <summary>
    /// Either side ends a deal awaiting receipt. The seller's cancel frees the bottles; the buyer's lets the seller
    /// offer the lot to the next bidder.
    /// </summary>
    Task<Result<AuctionDetailDto>> CancelAsync(Guid dealId, CancellationToken cancellationToken);

    /// <summary>The seller offers the lot to the highest bidder who has had no deal on it, at that bidder's highest bid.</summary>
    Task<Result<AuctionDetailDto>> OfferNextAsync(Guid auctionId, CancellationToken cancellationToken);

    /// <summary>The seller takes the bottles back instead of offering the lot to the next bidder.</summary>
    Task<Result<AuctionDetailDto>> ReleaseAsync(Guid auctionId, CancellationToken cancellationToken);

    /// <summary>The next bidder accepts the lot offered to them; the deal then awaits receipt like the winner's.</summary>
    Task<Result<AuctionDetailDto>> AcceptOfferAsync(Guid dealId, CancellationToken cancellationToken);

    /// <summary>The next bidder declines the lot offered to them; the seller decides again.</summary>
    Task<Result<AuctionDetailDto>> DeclineOfferAsync(Guid dealId, CancellationToken cancellationToken);

    /// <summary>
    /// The buyer of a completed deal adds the whole lot to their bar, also after first saying no. A bottle they already
    /// have, of the same catalog product, vintage and condition, joins that entry (#220).
    /// </summary>
    Task<Result<AuctionDetailDto>> AddToBarAsync(Guid dealId, CancellationToken cancellationToken);

    /// <summary>The buyer of a completed deal answers "No, thanks" to adding the lot; they can add it later.</summary>
    Task<Result<AuctionDetailDto>> SkipAddToBarAsync(Guid dealId, CancellationToken cancellationToken);
}
