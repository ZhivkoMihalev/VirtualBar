using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// Ends an auction now for the E2E suite (#215). It has no validation decorator: the only check is whether its own
/// conditional update found a running auction, and the endpoint that calls it exists only with <c>E2E:Enabled</c>.
/// </summary>
public sealed class E2eAuctionService(
    AppDbContext db,
    IAuctionCloser auctionCloser,
    TimeProvider timeProvider) : IE2eAuctionService
{
    public async Task<Result<bool>> EndNowAsync(Guid auctionId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;

        var moved = await db.Auctions
            .Where(a => a.Id == auctionId && !a.IsDeleted && a.Status == AuctionStatus.Active)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(a => a.EndsAt, now.AddSeconds(-1))
                .SetProperty(a => a.UpdatedAt, now), cancellationToken);

        if (moved == 0)
            return Result<bool>.NotFound("No running auction has this id.");

        // The job may close it first; the closer's own conditional update closes it once either way.
        await auctionCloser.CloseEndedAsync(cancellationToken);
        return Result<bool>.Ok(true);
    }
}
