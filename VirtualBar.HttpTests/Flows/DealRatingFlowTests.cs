using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VirtualBar.HttpTests.Support;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.HttpTests.Flows;

/// <summary>
/// Buyer and seller rate each other after a deal, end to end over HTTP on SQL Server (#128). Each rating stays hidden,
/// even from the collector it is about, until the other side has rated too or the 14 days have passed; then it shows on
/// the collector's ratings and next to their listings, and it can no longer change.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class DealRatingFlowTests(ApiHosts hosts)
{
    private ApiFactory Api => hosts.ConfirmationOff;

    [SqlServerFact]
    public async Task RateDeal_WhenBothSidesRateACompletedDeal_ShowsEachRatingOnlyOnceBothHaveRated()
    {
        var seller = await Collector.RegisterAsync(Api, "rated-seller");
        var buyer = await Collector.RegisterAsync(Api, "rating-buyer");
        var reader = await Collector.RegisterAsync(Api, "ratings-reader");
        var offerId = await CompletedDealAsync(seller, buyer);
        var listing = await seller.AddBottleAsync();
        await seller.ListForSaleAsync(listing);

        // 1. The buyer rates the seller: saved, hidden, and the seller is told without the stars.
        var rate = await buyer.Client.PostAsJsonAsync($"/api/offers/{offerId}/rating", new { stars = 5, comment = "  Perfect.  " });

        Assert.Equal(HttpStatusCode.OK, rate.StatusCode);
        var given = await rate.JsonAsync();
        Assert.Equal(5, given.GetProperty("stars").GetInt32());
        Assert.Equal("Perfect.", given.GetProperty("comment").GetString());
        Assert.Equal("Seller", given.GetProperty("ratedAs").GetString());
        Assert.True(given.GetProperty("dealCompleted").GetBoolean());
        Assert.False(given.GetProperty("isShown").GetBoolean());
        var notification = Assert.Single(await seller.NotificationsAsync("DealRated"));
        Assert.Equal(offerId, notification.GetProperty("resourceId").GetGuid());
        Assert.Equal(buyer.Id, notification.GetProperty("actorId").GetGuid());

        var hidden = await RatingsAsync(reader, seller.Id);
        Assert.Equal(0, hidden.GetProperty("count").GetInt32());
        Assert.Equal(JsonValueKind.Null, hidden.GetProperty("average").ValueKind);
        Assert.Empty(hidden.GetProperty("items").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, (await MarketplaceListingAsync(reader, listing)).GetProperty("ownerRating").ValueKind);

        // 2. While it is hidden, the buyer may still change it; the lists show it to its rater alone.
        await CollectorApi.AssertSucceededAsync(
            await buyer.Client.PutAsJsonAsync($"/api/offers/{offerId}/rating", new { stars = 4, comment = "Good." }));
        var sent = await OfferAsync(buyer, "sent", offerId);
        Assert.Equal(4, sent.GetProperty("myRating").GetProperty("stars").GetInt32());
        Assert.Equal(JsonValueKind.String, sent.GetProperty("ratingClosesAt").ValueKind);
        var received = await OfferAsync(seller, "received", offerId);
        Assert.Equal(JsonValueKind.Null, received.GetProperty("myRating").ValueKind);

        // 3. The seller rates the buyer: both ratings show, and the buyer's can no longer change.
        var answer = await seller.Client.PostAsJsonAsync($"/api/offers/{offerId}/rating", new { stars = 5 });

        Assert.True((await answer.JsonAsync()).GetProperty("isShown").GetBoolean());
        await CollectorApi.AssertRefusedAsync(
            await buyer.Client.PutAsJsonAsync($"/api/offers/{offerId}/rating", new { stars = 1 }), HttpStatusCode.Conflict);
        await CollectorApi.AssertRefusedAsync(
            await buyer.Client.PostAsJsonAsync($"/api/offers/{offerId}/rating", new { stars = 1 }), HttpStatusCode.Conflict);

        var sellerRatings = await RatingsAsync(reader, seller.Id);
        Assert.Equal(1, sellerRatings.GetProperty("count").GetInt32());
        Assert.Equal(4, sellerRatings.GetProperty("average").GetDouble());
        Assert.Equal(1, sellerRatings.GetProperty("asSellerCount").GetInt32());
        Assert.Equal(0, sellerRatings.GetProperty("asBuyerCount").GetInt32());
        var shown = Assert.Single(sellerRatings.GetProperty("items").EnumerateArray());
        Assert.Equal(buyer.Id, shown.GetProperty("raterId").GetGuid());
        Assert.Equal("Good.", shown.GetProperty("comment").GetString());
        Assert.True(shown.GetProperty("isShown").GetBoolean());
        Assert.False(sellerRatings.GetProperty("hasMore").GetBoolean());
        Assert.Equal(1, (await RatingsAsync(reader, buyer.Id)).GetProperty("asBuyerCount").GetInt32());

        var ownerRating = (await MarketplaceListingAsync(reader, listing)).GetProperty("ownerRating");
        Assert.Equal(4, ownerRating.GetProperty("average").GetDouble());
        Assert.Equal(1, ownerRating.GetProperty("count").GetInt32());
    }

    [SqlServerFact]
    public async Task RateDeal_WhenOnlyOneSideRatedAndTheFourteenDaysPassed_ShowsThatRating()
    {
        var seller = await Collector.RegisterAsync(Api, "silent-seller");
        var buyer = await Collector.RegisterAsync(Api, "rating-buyer");
        var offerId = await CompletedDealAsync(seller, buyer);
        await CollectorApi.AssertSucceededAsync(
            await seller.Client.PostAsJsonAsync($"/api/offers/{offerId}/rating", new { stars = 2 }));
        Assert.Equal(0, (await RatingsAsync(seller, buyer.Id)).GetProperty("count").GetInt32());

        // No endpoint moves time on, so the deal is moved back in the app's own database.
        await using (var scope = Api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offer = await db.Offers.SingleAsync(o => o.Id == offerId);
            offer.CompletedAt = DateTime.UtcNow.AddDays(-15);
            await db.SaveChangesAsync();
        }

        var buyerRatings = await RatingsAsync(seller, buyer.Id);
        Assert.Equal(1, buyerRatings.GetProperty("count").GetInt32());
        Assert.Equal(2, buyerRatings.GetProperty("average").GetDouble());
        await CollectorApi.AssertRefusedAsync(
            await buyer.Client.PostAsJsonAsync($"/api/offers/{offerId}/rating", new { stars = 5 }), HttpStatusCode.BadRequest);
        await CollectorApi.AssertRefusedAsync(
            await seller.Client.PutAsJsonAsync($"/api/offers/{offerId}/rating", new { stars = 5 }), HttpStatusCode.Conflict);
    }

    [SqlServerFact]
    public async Task RateDeal_WhenTheDealWasCancelled_LetsBothSidesRateIt()
    {
        var seller = await Collector.RegisterAsync(Api, "cancelling-seller");
        var buyer = await Collector.RegisterAsync(Api, "let-down-buyer");
        var offerId = await buyer.MakeOfferAsync(await seller.AddBottleAsync());
        await CollectorApi.AssertSucceededAsync(await seller.Client.PatchAsync($"/api/offers/{offerId}/accept", content: null));

        // A deal still awaiting the bottle has not ended, so nobody rates it yet.
        await CollectorApi.AssertRefusedAsync(
            await buyer.Client.PostAsJsonAsync($"/api/offers/{offerId}/rating", new { stars = 1 }), HttpStatusCode.BadRequest);

        await CollectorApi.AssertSucceededAsync(await seller.Client.PatchAsync($"/api/offers/{offerId}/cancel", content: null));
        var rate = await buyer.Client.PostAsJsonAsync($"/api/offers/{offerId}/rating", new { stars = 1, comment = "Cancelled after accepting." });

        Assert.Equal(HttpStatusCode.OK, rate.StatusCode);
        Assert.False((await rate.JsonAsync()).GetProperty("dealCompleted").GetBoolean());
        await CollectorApi.AssertSucceededAsync(
            await seller.Client.PostAsJsonAsync($"/api/offers/{offerId}/rating", new { stars = 4 }));
        var shown = Assert.Single((await RatingsAsync(buyer, seller.Id)).GetProperty("items").EnumerateArray());
        Assert.False(shown.GetProperty("dealCompleted").GetBoolean());
    }

    [SqlServerFact]
    public async Task RateDeal_WhenTheStarsAreOutOfRange_Returns400()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var buyer = await Collector.RegisterAsync(Api, "buyer");
        var offerId = await CompletedDealAsync(seller, buyer);

        var response = await buyer.Client.PostAsJsonAsync($"/api/offers/{offerId}/rating", new { stars = 6 });

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.BadRequest);
    }

    [SqlServerFact]
    public async Task GetRatings_WhenTheCollectorDoesNotExist_Returns404()
    {
        var reader = await Collector.RegisterAsync(Api, "ratings-reader");

        var response = await reader.Client.GetAsync($"/api/users/{Guid.NewGuid()}/ratings");

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.NotFound);
    }

    private static async Task<Guid> CompletedDealAsync(Collector seller, Collector buyer)
    {
        var offerId = await buyer.MakeOfferAsync(await seller.AddBottleAsync());
        await CollectorApi.AssertSucceededAsync(await seller.Client.PatchAsync($"/api/offers/{offerId}/accept", content: null));
        await CollectorApi.AssertSucceededAsync(await buyer.Client.PatchAsync($"/api/offers/{offerId}/confirm-receipt", content: null));
        return offerId;
    }

    private static async Task<JsonElement> RatingsAsync(Collector reader, Guid userId)
    {
        var response = await reader.Client.GetAsync($"/api/users/{userId}/ratings");
        await CollectorApi.AssertSucceededAsync(response);
        return await response.JsonAsync();
    }

    private static async Task<JsonElement> OfferAsync(Collector collector, string list, Guid offerId)
    {
        var response = await collector.Client.GetAsync($"/api/offers/{list}");
        await CollectorApi.AssertSucceededAsync(response);
        return (await response.JsonAsync()).EnumerateArray().Single(o => o.GetProperty("id").GetGuid() == offerId);
    }

    private static async Task<JsonElement> MarketplaceListingAsync(Collector reader, Guid bottleId)
    {
        var response = await reader.Client.GetAsync("/api/bottles/marketplace");
        await CollectorApi.AssertSucceededAsync(response);
        return (await response.JsonAsync()).EnumerateArray().Single(b => b.GetProperty("id").GetGuid() == bottleId);
    }
}
