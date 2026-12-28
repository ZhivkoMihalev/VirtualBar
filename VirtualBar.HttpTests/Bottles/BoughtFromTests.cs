using System.Net;
using System.Text.Json;
using VirtualBar.HttpTests.Support;

namespace VirtualBar.HttpTests.Bottles;

/// <summary>
/// Who a bottle was bought from is for logged-in collectors only, like the asking price (#261). The bottle endpoints stay
/// open to a visitor, who gets <c>acquiredFromUserId</c> and <c>acquiredFromDisplayName</c> as null.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class BoughtFromTests(ApiHosts hosts)
{
    private ApiFactory Api => hosts.ConfirmationOff;

    [SqlServerFact]
    public async Task GetBottles_WhenTheBottleWasBoughtThroughAnOffer_NameTheSellerToLoggedInCollectorsOnly()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var buyer = await Collector.RegisterAsync(Api, "buyer");
        var offerId = await buyer.MakeOfferAsync(await seller.AddBottleAsync());
        await CollectorApi.AssertSucceededAsync(await seller.Client.PatchAsync($"/api/offers/{offerId}/accept", content: null));
        await CollectorApi.AssertSucceededAsync(await buyer.Client.PatchAsync($"/api/offers/{offerId}/confirm-receipt", content: null));
        await CollectorApi.AssertSucceededAsync(await buyer.Client.PatchAsync($"/api/offers/{offerId}/add-to-bar", content: null));

        await AssertSellerIsForCollectorsOnlyAsync(buyer, seller);
    }

    [SqlServerFact]
    public async Task GetBottles_WhenTheBottleWasWonAtAnAuction_NameTheSellerToLoggedInCollectorsOnly()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var winner = await Collector.RegisterAsync(Api, "winner");
        var (_, dealId) = await AuctionApi.SoldAuctionAsync(Api, seller, winner);
        await CollectorApi.AssertSucceededAsync(await winner.Client.PostAsync($"/api/auctions/deals/{dealId}/confirm-receipt", content: null));
        await CollectorApi.AssertSucceededAsync(await winner.Client.PostAsync($"/api/auctions/deals/{dealId}/add-to-bar", content: null));

        await AssertSellerIsForCollectorsOnlyAsync(winner, seller);
    }

    /// <summary>Reads the owner's only bottle from the bar and by itself: as a visitor, then as another collector.</summary>
    private async Task AssertSellerIsForCollectorsOnlyAsync(Collector owner, Collector seller)
    {
        foreach (var bottle in await ReadBothWaysAsync(Api.CreateClient(), owner))
        {
            Assert.Equal(JsonValueKind.Null, bottle.GetProperty("acquiredFromUserId").ValueKind);
            Assert.Equal(JsonValueKind.Null, bottle.GetProperty("acquiredFromDisplayName").ValueKind);
        }

        var viewer = await Collector.RegisterAsync(Api, "viewer");
        foreach (var bottle in await ReadBothWaysAsync(viewer.Client, owner))
        {
            Assert.Equal(seller.Id, bottle.GetProperty("acquiredFromUserId").GetGuid());
            Assert.Equal(JsonValueKind.String, bottle.GetProperty("acquiredFromDisplayName").ValueKind);
        }
    }

    private static async Task<JsonElement[]> ReadBothWaysAsync(HttpClient client, Collector owner)
    {
        var bar = await client.GetAsync($"/api/bottles?userId={owner.Id}");
        Assert.Equal(HttpStatusCode.OK, bar.StatusCode);
        var onTheBar = Assert.Single((await bar.JsonAsync()).EnumerateArray());

        var one = await client.GetAsync($"/api/bottles/{onTheBar.GetProperty("id").GetGuid()}");
        Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        return [onTheBar, await one.JsonAsync()];
    }
}
