using VirtualBar.Application.Common;

namespace VirtualBar.Application.Interfaces;

/// <summary>
/// The one step the E2E suite needs that no user can take (#215): an auction runs at least a day, so a spec ends it now.
/// Reached only through <c>POST /api/e2e/auctions/{id}/end</c>, which the API maps only with <c>E2E:Enabled</c>, a
/// setting it refuses outside Development.
/// </summary>
public interface IE2eAuctionService
{
    /// <summary>
    /// Moves a running auction's end into the past and closes it as <c>AuctionCloseJob</c> would: sold to the leader
    /// when the reserve is met, otherwise unsold.
    /// </summary>
    /// <returns>Not found when no running auction has that id.</returns>
    Task<Result<bool>> EndNowAsync(Guid auctionId, CancellationToken cancellationToken);
}
