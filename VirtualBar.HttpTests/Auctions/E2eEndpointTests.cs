using System.Net;
using VirtualBar.HttpTests.Support;

namespace VirtualBar.HttpTests.Auctions;

/// <summary>
/// The E2E suite's endpoint that ends an auction now (#215): with <c>E2E:Enabled</c>, as the E2E workflow runs the app,
/// it closes the auction as the job would; without the setting the route does not exist.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class E2eEndpointTests(ApiHosts hosts)
{
    private static string EndRoute(Guid auctionId) => $"/api/e2e/auctions/{auctionId}/end";

    [SqlServerFact]
    public async Task EndAuction_WhenE2eIsEnabled_SellsTheLotToTheLeader()
    {
        var api = hosts.E2eEnabled;
        var seller = await Collector.RegisterAsync(api, "e2e-seller");
        var bidder = await Collector.RegisterAsync(api, "e2e-bidder");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());
        await bidder.BidAsync(auctionId, 100m);

        var response = await bidder.Client.PostAsync(EndRoute(auctionId), null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var won = await (await bidder.Client.GetAsync($"/api/auctions/{auctionId}")).JsonAsync();
        Assert.Equal("Sold", won.GetProperty("status").GetString());
        Assert.Equal("AwaitingReceipt", won.GetProperty("deal").GetProperty("status").GetString());
        Assert.Single(await bidder.NotificationsAsync("AuctionWon"));
    }

    [SqlServerFact]
    public async Task EndAuction_WhenTheAuctionHasEnded_Answers404WithAnError()
    {
        var api = hosts.E2eEnabled;
        var seller = await Collector.RegisterAsync(api, "e2e-ended");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await seller.Client.PostAsync(EndRoute(auctionId), null)).StatusCode);

        var response = await seller.Client.PostAsync(EndRoute(auctionId), null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("No running auction has this id.", (await response.JsonAsync()).GetProperty("error").GetString());
    }

    [SqlServerFact]
    public async Task EndAuction_WhenThereIsNoToken_Answers401()
    {
        var response = await hosts.E2eEnabled.CreateClient().PostAsync(EndRoute(Guid.NewGuid()), null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [SqlServerFact]
    public async Task EndAuction_WithoutTheSetting_IsNoRouteAndTheAuctionRuns()
    {
        var api = hosts.ConfirmationOff;
        var seller = await Collector.RegisterAsync(api, "no-e2e");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());

        var response = await seller.Client.PostAsync(EndRoute(auctionId), null);

        // No route: a POST to any unknown /api route answers 405 today (#229), so the request is refused either way and
        // the auction runs on.
        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        var auction = await (await seller.Client.GetAsync($"/api/auctions/{auctionId}")).JsonAsync();
        Assert.Equal("Active", auction.GetProperty("status").GetString());
    }
}
