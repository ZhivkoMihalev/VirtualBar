using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Auctions;

namespace VirtualBar.Application.Interfaces;

/// <summary>Auctions (#215): starting, changing and cancelling one, bidding, watching, and reading them.</summary>
public interface IAuctionService
{
    /// <summary>Starts an auction for free bottles of the caller's bar, reserving them at once.</summary>
    Task<Result<AuctionDetailDto>> StartAsync(StartAuctionRequest request, CancellationToken cancellationToken);

    /// <summary>The seller changes the title, description and prices of an auction that has no bid yet.</summary>
    Task<Result<AuctionDetailDto>> EditAsync(Guid auctionId, EditAuctionRequest request, CancellationToken cancellationToken);

    /// <summary>The seller cancels an auction that has no bid yet; the bottles are freed.</summary>
    Task<Result<AuctionDetailDto>> CancelAsync(Guid auctionId, CancellationToken cancellationToken);

    /// <summary>An admin cancels a running auction, bids or not; the bottles are freed and the bidders told.</summary>
    Task<Result<AuctionDetailDto>> AdminCancelAsync(Guid auctionId, CancellationToken cancellationToken);

    /// <summary>
    /// A bid, decided by the database against the auction's current price: a bid another one outran answers
    /// <c>409</c>, and the controller adds the fresh auction to it.
    /// </summary>
    Task<Result<AuctionDetailDto>> PlaceBidAsync(Guid auctionId, PlaceBidRequest request, CancellationToken cancellationToken);

    /// <summary>The caller watches an auction, to be told before it ends; watching twice changes nothing.</summary>
    Task<Result<bool>> WatchAsync(Guid auctionId, CancellationToken cancellationToken);

    /// <summary>The caller stops watching an auction; it is fine if they never watched it.</summary>
    Task<Result<bool>> UnwatchAsync(Guid auctionId, CancellationToken cancellationToken);

    /// <summary>An auction's page, as the caller (or a visitor) may see it.</summary>
    Task<Result<AuctionDetailDto>> GetAsync(Guid auctionId, CancellationToken cancellationToken);

    /// <summary>One page of the running auctions, the soonest to end first.</summary>
    Task<Result<PagedResult<AuctionCardDto>>> ListActiveAsync(AuctionListQuery query, CancellationToken cancellationToken);

    /// <summary>The caller's own auctions, every status, the newest first.</summary>
    Task<Result<List<AuctionCardDto>>> ListSellingAsync(CancellationToken cancellationToken);

    /// <summary>The auctions the caller bid on or watches, every status, the running ones first.</summary>
    Task<Result<List<AuctionCardDto>>> ListBiddingAsync(CancellationToken cancellationToken);
}
