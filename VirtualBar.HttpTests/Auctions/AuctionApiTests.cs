using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VirtualBar.HttpTests.Support;

namespace VirtualBar.HttpTests.Auctions;

/// <summary>
/// The auction endpoints over HTTP (#215): what the auction page sends and reads, in the JSON the frontend parses. The
/// rules themselves are pinned by the service tests; these pin the routes, the status codes, the
/// <c>{ error, reason }</c> bodies, the 409 that carries the auction as it now stands, and what a visitor sees.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AuctionApiTests(ApiHosts hosts)
{
    private ApiFactory Api => hosts.ConfirmationOff;

    [SqlServerFact]
    public async Task Start_WhenTheSellerAcceptsTheLegalNotice_Returns201WithTheRunningAuction()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var bottleId = await seller.AddBottleAsync();
        await seller.UploadPhotoAsync(bottleId);

        var response = await seller.Client.PostAsJsonAsync("/api/auctions", AuctionApi.StartRequest(null, bottleId));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var auction = await response.JsonAsync();
        var id = auction.GetProperty("id").GetGuid();
        Assert.EndsWith($"/api/auctions/{id}", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Active", auction.GetProperty("status").GetString());
        Assert.Equal("EUR", auction.GetProperty("currency").GetString());
        Assert.Equal(100m, auction.GetProperty("startingPrice").GetDecimal());
        Assert.Equal(100m, auction.GetProperty("nextMinimumBid").GetDecimal());
        Assert.True(auction.GetProperty("incrementIsAutomatic").GetBoolean());
        Assert.Equal(0, auction.GetProperty("bidsCount").GetInt32());
        Assert.True(auction.GetProperty("canEdit").GetBoolean());
        Assert.Equal(seller.Id, auction.GetProperty("seller").GetProperty("id").GetGuid());
        var item = Assert.Single(auction.GetProperty("items").EnumerateArray());
        Assert.Equal(bottleId, item.GetProperty("bottleId").GetGuid());
        Assert.Equal(1, item.GetProperty("quantity").GetInt32());
        // The bottle's photos (#237): the cover, and every photo in "imageUrls".
        var photo = Assert.Single(item.GetProperty("imageUrls").EnumerateArray()).GetString();
        Assert.StartsWith("/uploads/bottles/", photo);
        Assert.Equal(photo, item.GetProperty("coverImageUrl").GetString());
        Assert.Equal(photo, auction.GetProperty("coverImageUrl").GetString());
    }

    /// <summary>A sale shows the bottle (#237): a lot with a bottle without a photo is refused with the reason.</summary>
    [SqlServerFact]
    public async Task Start_WhenABottleOfTheLotHasNoPhoto_Returns409WithThePhotoRequiredReason()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var pictured = await seller.AddBottleAsync();
        await seller.UploadPhotoAsync(pictured);
        var bare = await seller.AddBottleAsync();

        var response = await seller.Client.PostAsJsonAsync("/api/auctions", AuctionApi.StartRequest(null, pictured, bare));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.JsonAsync();
        Assert.Equal("PhotoRequired", body.GetProperty("reason").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
    }

    [SqlServerFact]
    public async Task Start_WhenTheLegalNoticeIsNotAccepted_Returns400()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var bottleId = await seller.AddBottleAsync();

        var response = await seller.Client.PostAsJsonAsync("/api/auctions", new
        {
            title = CollectorApi.UniqueName("auction"),
            currency = "EUR",
            startingPrice = 100m,
            items = new[] { new { bottleId, quantity = 1 } },
            acceptLegalNotice = false,
        });

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.BadRequest);
    }

    [SqlServerFact]
    public async Task PlaceBid_WhenTheBidClearsTheMinimum_Returns200WithTheNewPrice()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var bidder = await Collector.RegisterAsync(Api, "bidder");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());

        var response = await bidder.Client.PostAsJsonAsync($"/api/auctions/{auctionId}/bids", new { amount = 100m });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auction = await response.JsonAsync();
        Assert.Equal(100m, auction.GetProperty("currentPrice").GetDecimal());
        // The automatic increment: 5 % of 100.
        Assert.Equal(105m, auction.GetProperty("nextMinimumBid").GetDecimal());
        Assert.Equal(1, auction.GetProperty("bidsCount").GetInt32());
        Assert.True(auction.GetProperty("isLeading").GetBoolean());
        var bid = Assert.Single(auction.GetProperty("bids").EnumerateArray());
        Assert.True(bid.GetProperty("isMine").GetBoolean());
        Assert.Equal(1, bid.GetProperty("bidderNumber").GetInt32());
        // Only the seller sees who bid.
        Assert.Equal(JsonValueKind.Null, bid.GetProperty("bidderDisplayName").ValueKind);
    }

    [SqlServerFact]
    public async Task PlaceBid_WhenTheBidIsBelowTheMinimum_Returns400WithTheBidTooLowReason()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var bidder = await Collector.RegisterAsync(Api, "bidder");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());

        var response = await bidder.Client.PostAsJsonAsync($"/api/auctions/{auctionId}/bids", new { amount = 99m });

        await AuthApi.AssertErrorAsync(response, HttpStatusCode.BadRequest, "BidTooLow");
    }

    /// <summary>
    /// A bid sent from a page loaded before another collector's bid answers 409 with the auction as it now stands, so
    /// the page says who outbid whom at what price, as when two bids race (#234).
    /// </summary>
    [SqlServerFact]
    public async Task PlaceBid_WhenAnotherBidMadeThePageStale_Returns409WithTheReasonAndTheAuction()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var first = await Collector.RegisterAsync(Api, "first");
        var second = await Collector.RegisterAsync(Api, "second");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());
        await first.BidAsync(auctionId, 100m);

        var response = await second.Client.PostAsJsonAsync($"/api/auctions/{auctionId}/bids", new { amount = 100m });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.JsonAsync();
        Assert.Contains("105", body.GetProperty("error").GetString());
        Assert.Equal("BidTooLow", body.GetProperty("reason").GetString());
        var auction = body.GetProperty("auction");
        Assert.Equal(auctionId, auction.GetProperty("id").GetGuid());
        Assert.Equal(1, auction.GetProperty("bidsCount").GetInt32());
        Assert.Equal(100m, auction.GetProperty("currentPrice").GetDecimal());
        Assert.Equal(105m, auction.GetProperty("nextMinimumBid").GetDecimal());
        Assert.False(auction.GetProperty("isLeading").GetBoolean());
    }

    /// <summary>The 409 of a bid carries the auction as it stands, so the page shows the new state without a second request.</summary>
    [SqlServerFact]
    public async Task PlaceBid_WhenTheAuctionHasEnded_Returns409WithTheReasonAndTheAuction()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var bidder = await Collector.RegisterAsync(Api, "bidder");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());
        await AuctionApi.MoveEndIntoThePastAsync(Api, auctionId);

        var response = await bidder.Client.PostAsJsonAsync($"/api/auctions/{auctionId}/bids", new { amount = 100m });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.JsonAsync();
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
        Assert.Equal("AuctionEnded", body.GetProperty("reason").GetString());
        Assert.Equal(auctionId, body.GetProperty("auction").GetProperty("id").GetGuid());
        Assert.Equal(0, body.GetProperty("auction").GetProperty("bidsCount").GetInt32());
    }

    [SqlServerFact]
    public async Task PlaceBid_WhenTheSellerBidsOnTheirOwnAuction_Returns403()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());

        var response = await seller.Client.PostAsJsonAsync($"/api/auctions/{auctionId}/bids", new { amount = 100m });

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    /// <summary>A visitor sees the auction and its bids, but not the reserve or who bid; the seller sees both.</summary>
    [SqlServerFact]
    public async Task Get_WhenAVisitorOpensAnAuction_Returns200WithoutTheSellersFields()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var bidder = await Collector.RegisterAsync(Api, "bidder");
        var bottleId = await seller.AddBottleAsync();
        await seller.UploadPhotoAsync(bottleId);
        var auctionId = await CollectorApi.IdAsync(await seller.Client.PostAsJsonAsync("/api/auctions", new
        {
            title = CollectorApi.UniqueName("auction"),
            currency = "EUR",
            startingPrice = 100m,
            reservePrice = 150m,
            items = new[] { new { bottleId, quantity = 1 } },
            acceptLegalNotice = true,
        }));
        await bidder.BidAsync(auctionId, 100m);

        var visitorResponse = await Api.CreateClient().GetAsync($"/api/auctions/{auctionId}");
        var sellerView = await (await seller.Client.GetAsync($"/api/auctions/{auctionId}")).JsonAsync();

        Assert.Equal(HttpStatusCode.OK, visitorResponse.StatusCode);
        var visitorView = await visitorResponse.JsonAsync();
        Assert.Equal(JsonValueKind.Null, visitorView.GetProperty("reservePrice").ValueKind);
        Assert.False(visitorView.GetProperty("reserveMet").GetBoolean());
        Assert.False(visitorView.GetProperty("isLeading").GetBoolean());
        Assert.False(visitorView.GetProperty("canEdit").GetBoolean());
        Assert.Equal(JsonValueKind.Null, visitorView.GetProperty("deal").ValueKind);
        var visitorBid = Assert.Single(visitorView.GetProperty("bids").EnumerateArray());
        Assert.False(visitorBid.GetProperty("isMine").GetBoolean());
        Assert.Equal(JsonValueKind.Null, visitorBid.GetProperty("bidderDisplayName").ValueKind);

        Assert.Equal(150m, sellerView.GetProperty("reservePrice").GetDecimal());
        Assert.False(string.IsNullOrEmpty(
            Assert.Single(sellerView.GetProperty("bids").EnumerateArray()).GetProperty("bidderDisplayName").GetString()));
    }

    [SqlServerFact]
    public async Task Get_WhenTheAuctionDoesNotExist_Returns404()
    {
        var response = await Api.CreateClient().GetAsync($"/api/auctions/{Guid.NewGuid()}");

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.NotFound);
    }

    [SqlServerFact]
    public async Task ListActive_WhenFilteredByCategory_ListsOnlyAuctionsWithABottleOfIt()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var tequilaId = await CollectorApi.IdAsync(await seller.Client.PostAsJsonAsync(
            "/api/bottles", new { name = CollectorApi.UniqueName("tequila"), category = "Tequila" }));
        var tequilaAuctionId = await StartOneDayAuctionAsync(seller, tequilaId);
        var rumAuctionId = await StartOneDayAuctionAsync(seller, await seller.AddBottleAsync());

        var response = await Api.CreateClient().GetAsync("/api/auctions?category=Tequila&pageSize=48");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.JsonAsync();
        var ids = page.GetProperty("items").EnumerateArray().Select(card => card.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(tequilaAuctionId, ids);
        Assert.DoesNotContain(rumAuctionId, ids);
        Assert.Equal(JsonValueKind.False, page.GetProperty("hasMore").ValueKind);
        var card = page.GetProperty("items").EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == tequilaAuctionId);
        Assert.Equal(1, card.GetProperty("bottlesCount").GetInt32());
        Assert.Equal(100m, card.GetProperty("currentPrice").GetDecimal());
        Assert.Equal("Active", card.GetProperty("status").GetString());
    }

    /// <summary>An undefined category never lists every auction: model binding refuses it, with its own validation body.</summary>
    [SqlServerFact]
    public async Task ListActive_WhenTheCategoryIsUnknown_Returns400()
    {
        var response = await Api.CreateClient().GetAsync("/api/auctions?category=99");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.JsonAsync()).GetProperty("errors").TryGetProperty("Category", out _));
    }

    [SqlServerFact]
    public async Task ListSellingAndBidding_WhenACollectorBid_ListTheAuctionForBothSides()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var bidder = await Collector.RegisterAsync(Api, "bidder");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());
        await bidder.BidAsync(auctionId, 100m);

        var selling = await (await seller.Client.GetAsync("/api/auctions/selling")).JsonAsync();
        var bidding = await (await bidder.Client.GetAsync("/api/auctions/bidding")).JsonAsync();

        Assert.Contains(auctionId, selling.EnumerateArray().Select(card => card.GetProperty("id").GetGuid()));
        Assert.Contains(auctionId, bidding.EnumerateArray().Select(card => card.GetProperty("id").GetGuid()));
    }

    /// <summary>A visitor sees on the public bar which bottle is in a running auction, to link it.</summary>
    [SqlServerFact]
    public async Task GetBottlesByUser_WhenABottleIsInARunningAuction_CarriesTheAuctionIdForAVisitor()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var auctionedId = await seller.AddBottleAsync();
        var otherId = await seller.AddBottleAsync();
        var auctionId = await seller.StartAuctionAsync(auctionedId);

        var response = await Api.CreateClient().GetAsync($"/api/bottles?userId={seller.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bottles = (await response.JsonAsync()).EnumerateArray().ToList();
        Assert.Equal(auctionId, bottles.Single(b => b.GetProperty("id").GetGuid() == auctionedId).GetProperty("auctionId").GetGuid());
        Assert.Equal(JsonValueKind.Null, bottles.Single(b => b.GetProperty("id").GetGuid() == otherId).GetProperty("auctionId").ValueKind);
    }

    [SqlServerFact]
    public async Task GetProduct_WhenAProductsBottleIsAuctioned_ListsTheAuctionForAVisitor()
    {
        var productId = await CatalogData.SeedProductAsync(Api);
        var seller = await Collector.RegisterAsync(Api, "seller");
        var bottleId = await CollectorApi.IdAsync(await seller.Client.PostAsJsonAsync(
            "/api/bottles", new { name = CollectorApi.UniqueName("product bottle"), category = "Rum", productId }));
        var auctionId = await seller.StartAuctionAsync(bottleId);

        var response = await Api.CreateClient().GetAsync($"/api/products/{productId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auction = Assert.Single((await response.JsonAsync()).GetProperty("auctions").EnumerateArray());
        Assert.Equal(auctionId, auction.GetProperty("id").GetGuid());
    }

    /// <summary>Watching twice keeps one watch, and unwatching twice is no error: the star button can be clicked freely.</summary>
    [SqlServerFact]
    public async Task WatchAndUnwatch_WhenRepeated_AreIdempotent()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var watcher = await Collector.RegisterAsync(Api, "watcher");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());

        await CollectorApi.AssertSucceededAsync(await watcher.Client.PutAsync($"/api/auctions/{auctionId}/watch", content: null));
        await CollectorApi.AssertSucceededAsync(await watcher.Client.PutAsync($"/api/auctions/{auctionId}/watch", content: null));
        Assert.True((await (await watcher.Client.GetAsync($"/api/auctions/{auctionId}")).JsonAsync()).GetProperty("isWatching").GetBoolean());

        await CollectorApi.AssertSucceededAsync(await watcher.Client.DeleteAsync($"/api/auctions/{auctionId}/watch"));
        await CollectorApi.AssertSucceededAsync(await watcher.Client.DeleteAsync($"/api/auctions/{auctionId}/watch"));
        Assert.False((await (await watcher.Client.GetAsync($"/api/auctions/{auctionId}")).JsonAsync()).GetProperty("isWatching").GetBoolean());
    }

    [SqlServerFact]
    public async Task Watch_WhenTheSellerWatchesTheirOwnAuction_Returns403()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());

        var response = await seller.Client.PutAsync($"/api/auctions/{auctionId}/watch", content: null);

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    /// <summary>A one-day auction, so it lists among the first: the list runs by the end, the soonest first.</summary>
    private static async Task<Guid> StartOneDayAuctionAsync(Collector seller, Guid bottleId)
    {
        await seller.UploadPhotoAsync(bottleId);
        return await CollectorApi.IdAsync(await seller.Client.PostAsJsonAsync("/api/auctions", new
        {
            title = CollectorApi.UniqueName("auction"),
            currency = "EUR",
            startingPrice = 100m,
            durationDays = 1,
            items = new[] { new { bottleId, quantity = 1 } },
            acceptLegalNotice = true,
        }));
    }
}
