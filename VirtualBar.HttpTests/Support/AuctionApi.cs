using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VirtualBar.Application.Interfaces;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.HttpTests.Support;

/// <summary>
/// Auctions set up the way the frontend does (#215), plus the one step no endpoint offers: the end. An auction runs
/// at least a day, so a test moves its end into the past in the app's own database and runs the job's closer, which
/// <c>AuctionCloseJob</c> would run within a minute.
/// </summary>
internal static class AuctionApi
{
    /// <summary>The start request the auction page sends: one of each bottle, 100 EUR, the legal notice accepted.</summary>
    public static object StartRequest(decimal? minIncrement = null, params Guid[] bottleIds) => new
    {
        title = CollectorApi.UniqueName("auction"),
        currency = "EUR",
        startingPrice = 100m,
        minIncrement,
        items = bottleIds.Select(bottleId => new { bottleId, quantity = 1 }),
        acceptLegalNotice = true,
    };

    /// <summary>Starts an auction of one of each bottle, each given a photo first, as a lot needs (#237).</summary>
    public static async Task<Guid> StartAuctionAsync(this Collector seller, params Guid[] bottleIds)
    {
        foreach (var bottleId in bottleIds)
            await seller.UploadPhotoAsync(bottleId);

        return await CollectorApi.IdAsync(await seller.Client.PostAsJsonAsync("/api/auctions", StartRequest(null, bottleIds)));
    }

    public static async Task BidAsync(this Collector bidder, Guid auctionId, decimal amount) =>
        await CollectorApi.AssertSucceededAsync(
            await bidder.Client.PostAsJsonAsync($"/api/auctions/{auctionId}/bids", new { amount }));

    /// <summary>Moves the auction's end a minute into the past, without closing it: as before the job's next run.</summary>
    public static async Task MoveEndIntoThePastAsync(ApiFactory api, Guid auctionId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var auction = await db.Auctions.SingleAsync(a => a.Id == auctionId);
        auction.EndsAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
    }

    /// <summary>Ends the auction now and closes it as the job does. The job itself may close it first; either way it closes once.</summary>
    public static async Task EndAsync(ApiFactory api, Guid auctionId)
    {
        await MoveEndIntoThePastAsync(api, auctionId);

        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAuctionCloser>().CloseEndedAsync(CancellationToken.None);
    }

    /// <summary>An auction of a new bottle of the seller's, won by the buyer at 100 and closed: its deal awaits receipt.</summary>
    public static async Task<(Guid AuctionId, Guid DealId)> SoldAuctionAsync(ApiFactory api, Collector seller, Collector buyer)
    {
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());
        await buyer.BidAsync(auctionId, 100m);
        await EndAsync(api, auctionId);

        var response = await buyer.Client.GetAsync($"/api/auctions/{auctionId}");
        await CollectorApi.AssertSucceededAsync(response);
        return (auctionId, (await response.JsonAsync()).GetProperty("deal").GetProperty("id").GetGuid());
    }
}
