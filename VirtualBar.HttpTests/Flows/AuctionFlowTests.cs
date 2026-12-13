using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VirtualBar.HttpTests.Support;

namespace VirtualBar.HttpTests.Flows;

/// <summary>
/// An auction end to end over HTTP, one token per collector (#215): bids, the close the job runs, the winner's receipt
/// and bar choice, the ratings, and the second chance when a winner backs out. Each step has to reach the other side as
/// a notification and the sale has to earn its badges: the chain <c>VirtualBar.Tests/Integration/AuctionFlowTests</c>
/// proves at service level, here through the controllers, the real DI graph and SQL Server.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AuctionFlowTests(ApiHosts hosts)
{
    private ApiFactory Api => hosts.ConfirmationOff;

    [SqlServerFact]
    public async Task ConfirmReceipt_WhenTheWinnerConfirms_MovesTheLotAndAwardsTheBadges()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var winner = await Collector.RegisterAsync(Api, "winner");
        var loser = await Collector.RegisterAsync(Api, "loser");
        var bottleId = await seller.AddBottleAsync();
        var auctionId = await seller.StartAuctionAsync(bottleId);

        // 1. Two bids: the seller hears of the first, the first bidder that they were outbid.
        await loser.BidAsync(auctionId, 100m);
        await winner.BidAsync(auctionId, 105m);
        Assert.Single(await seller.NotificationsAsync("AuctionFirstBid"));
        Assert.Single(await loser.NotificationsAsync("AuctionOutbid"));

        // 2. The auction ends: the winner has a deal awaiting receipt, the bottle is reserved for them.
        await AuctionApi.EndAsync(Api, auctionId);

        Assert.Single(await winner.NotificationsAsync("AuctionWon"));
        Assert.Single(await loser.NotificationsAsync("AuctionLost"));
        Assert.Single(await seller.NotificationsAsync("AuctionEnded"));
        var won = await (await winner.Client.GetAsync($"/api/auctions/{auctionId}")).JsonAsync();
        Assert.Equal("Sold", won.GetProperty("status").GetString());
        var deal = won.GetProperty("deal");
        Assert.Equal("AwaitingReceipt", deal.GetProperty("status").GetString());
        Assert.Equal(105m, deal.GetProperty("price").GetDecimal());
        var dealId = deal.GetProperty("id").GetGuid();
        Assert.Equal(1, (await (await seller.Client.GetAsync($"/api/bottles/{bottleId}")).JsonAsync())
            .GetProperty("reservedQuantity").GetInt32());

        // 3. The winner confirms receiving it: the deal completes, the bottle leaves the seller's bar.
        var confirm = await winner.Client.PostAsync($"/api/auctions/deals/{dealId}/confirm-receipt", content: null);

        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var completed = (await confirm.JsonAsync()).GetProperty("deal");
        Assert.Equal("Completed", completed.GetProperty("status").GetString());
        Assert.Equal("Pending", completed.GetProperty("barChoice").GetString());
        Assert.Single(await seller.NotificationsAsync("AuctionSaleCompleted"));
        Assert.Single(await winner.NotificationsAsync("AuctionAddToBarOffered"));
        Assert.Equal(HttpStatusCode.NotFound, (await seller.Client.GetAsync($"/api/bottles/{bottleId}")).StatusCode);

        // 4. The winner adds it to their bar, which remembers the seller.
        var add = await winner.Client.PostAsync($"/api/auctions/deals/{dealId}/add-to-bar", content: null);

        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        Assert.Equal("Added", (await add.JsonAsync()).GetProperty("deal").GetProperty("barChoice").GetString());
        var bought = Assert.Single((await (await winner.Client.GetAsync($"/api/bottles?userId={winner.Id}")).JsonAsync()).EnumerateArray());
        Assert.Equal(seller.Id, bought.GetProperty("acquiredFromUserId").GetGuid());
        Assert.Equal(JsonValueKind.Null, bought.GetProperty("auctionId").ValueKind);

        // 5. Each side earns their badges.
        var sellerBadges = await seller.EarnedBadgesAsync();
        var winnerBadges = await winner.EarnedBadgesAsync();
        Assert.True(sellerBadges["FirstSale"]);
        Assert.True(sellerBadges["FirstAuctionSold"]);
        Assert.True(winnerBadges["FirstPurchase"]);
        Assert.False(winnerBadges["FirstAuctionSold"]);
    }

    /// <summary>Both sides rate the auction deal: each rating hidden until the other has rated, then shown on the bar.</summary>
    [SqlServerFact]
    public async Task RateAuctionDeal_WhenBothSidesRate_ShowsBothRatings()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var buyer = await Collector.RegisterAsync(Api, "buyer");
        var (auctionId, dealId) = await AuctionApi.SoldAuctionAsync(Api, seller, buyer);
        await CollectorApi.AssertSucceededAsync(
            await buyer.Client.PostAsync($"/api/auctions/deals/{dealId}/confirm-receipt", content: null));

        var first = await buyer.Client.PostAsJsonAsync($"/api/auctions/deals/{dealId}/rating", new { stars = 5, comment = "Well packed." });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var buyersRating = await first.JsonAsync();
        Assert.Equal("Auction", buyersRating.GetProperty("kind").GetString());
        Assert.Equal(dealId, buyersRating.GetProperty("auctionDealId").GetGuid());
        Assert.Equal(auctionId, buyersRating.GetProperty("auctionId").GetGuid());
        Assert.Equal(JsonValueKind.Null, buyersRating.GetProperty("offerId").ValueKind);
        Assert.Equal("Seller", buyersRating.GetProperty("ratedAs").GetString());
        Assert.False(buyersRating.GetProperty("isShown").GetBoolean());
        Assert.Single(await seller.NotificationsAsync("AuctionDealRated"));
        Assert.Equal(0, await ShownRatingsAsync(buyer, seller.Id));

        await CollectorApi.AssertSucceededAsync(
            await seller.Client.PostAsJsonAsync($"/api/auctions/deals/{dealId}/rating", new { stars = 4 }));

        Assert.Single(await buyer.NotificationsAsync("AuctionDealRated"));
        Assert.Equal(1, await ShownRatingsAsync(buyer, seller.Id));
        Assert.Equal(1, await ShownRatingsAsync(seller, buyer.Id));
        var mine = (await (await buyer.Client.GetAsync($"/api/auctions/{auctionId}")).JsonAsync())
            .GetProperty("deal").GetProperty("myRating");
        Assert.True(mine.GetProperty("isShown").GetBoolean());
        await CollectorApi.AssertRefusedAsync(
            await buyer.Client.PutAsJsonAsync($"/api/auctions/deals/{dealId}/rating", new { stars = 1 }), HttpStatusCode.Conflict);
    }

    /// <summary>
    /// The winner backs out: the seller is told and decides, offers the lot to the next bidder, who accepts at their own
    /// highest bid and then has a deal awaiting receipt.
    /// </summary>
    [SqlServerFact]
    public async Task CancelDeal_WhenTheWinnerBacksOut_TheSellerOffersTheLotToTheNextBidder()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var winner = await Collector.RegisterAsync(Api, "winner");
        var runnerUp = await Collector.RegisterAsync(Api, "runner-up");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());
        await runnerUp.BidAsync(auctionId, 100m);
        await winner.BidAsync(auctionId, 105m);
        await AuctionApi.EndAsync(Api, auctionId);
        var dealId = (await (await winner.Client.GetAsync($"/api/auctions/{auctionId}")).JsonAsync())
            .GetProperty("deal").GetProperty("id").GetGuid();

        await CollectorApi.AssertSucceededAsync(await winner.Client.PostAsync($"/api/auctions/deals/{dealId}/cancel", content: null));

        Assert.Single(await seller.NotificationsAsync("AuctionBuyerBackedOut"));
        var decision = (await (await seller.Client.GetAsync($"/api/auctions/{auctionId}")).JsonAsync()).GetProperty("pendingSellerDecision");
        Assert.Equal(runnerUp.Id, decision.GetProperty("nextBidderId").GetGuid());
        Assert.Equal(100m, decision.GetProperty("nextPrice").GetDecimal());

        var offerNext = await seller.Client.PostAsync($"/api/auctions/{auctionId}/offer-next", content: null);

        await CollectorApi.AssertSucceededAsync(offerNext);
        Assert.Single(await runnerUp.NotificationsAsync("AuctionLotOffered"));
        var offered = (await (await runnerUp.Client.GetAsync($"/api/auctions/{auctionId}")).JsonAsync()).GetProperty("deal");
        Assert.Equal("Offered", offered.GetProperty("status").GetString());

        var accept = await runnerUp.Client.PostAsync($"/api/auctions/deals/{offered.GetProperty("id").GetGuid()}/accept", content: null);

        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);
        var accepted = (await accept.JsonAsync()).GetProperty("deal");
        Assert.Equal("AwaitingReceipt", accepted.GetProperty("status").GetString());
        Assert.Equal(100m, accepted.GetProperty("price").GetDecimal());
        Assert.Single(await seller.NotificationsAsync("AuctionLotOfferAnswered"));
    }

    private static async Task<int> ShownRatingsAsync(Collector viewer, Guid userId)
    {
        var response = await viewer.Client.GetAsync($"/api/users/{userId}/ratings");
        await CollectorApi.AssertSucceededAsync(response);
        return (await response.JsonAsync()).GetProperty("count").GetInt32();
    }
}
