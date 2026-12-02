using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VirtualBar.HttpTests.Support;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.HttpTests.Flows;

/// <summary>
/// Deals that happen at the same moment (#130). Accepting an offer declined the bottle's other offers inside its own
/// transaction, so accepts waited for each other's rows, SQL Server ended one of them as a deadlock victim, and that
/// seller got a 500. Only SQL Server locks rows this way: the SQLite tests of the service cannot see it.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class RacingDealTests(ApiHosts hosts)
{
    private ApiFactory Api => hosts.ConfirmationOff;

    /// <summary>
    /// One offer more than there are bottles, all accepted at once, several times: every bottle has one winner, and the
    /// last offer is refused and then declined, its buyer told once (#130).
    /// </summary>
    [SqlServerTheory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task AcceptOffer_WhenAcceptsRaceForTheLastBottle_RefusesTheLoserWith409(int quantity)
    {
        const int rounds = 5;
        var seller = await Collector.RegisterAsync(Api, "seller");
        var buyers = await RegisterAsync("buyer", quantity + 1);

        for (var round = 1; round <= rounds; round++)
        {
            var bottleId = await AddBottlesAsync(seller, quantity);
            var offerIds = new List<Guid>();
            foreach (var buyer in buyers)
                offerIds.Add(await buyer.MakeOfferAsync(bottleId));

            var answers = await Task.WhenAll(offerIds.Select(offerId => AcceptAsync(seller, offerId)));

            Assert.Equal(quantity, answers.Count(answer => answer.StatusCode == HttpStatusCode.OK));
            var refused = Assert.Single(answers, answer => answer.StatusCode != HttpStatusCode.OK);
            await CollectorApi.AssertRefusedAsync(refused, HttpStatusCode.Conflict);

            var bottle = await (await seller.Client.GetAsync($"/api/bottles/{bottleId}")).JsonAsync();
            Assert.Equal(quantity, bottle.GetProperty("reservedQuantity").GetInt32());

            var received = await OffersAsync(seller, "received");
            Assert.Equal(quantity, offerIds.Count(offerId => Status(received, offerId) == "AwaitingReceipt"));
            var loser = offerIds.FindIndex(offerId => Status(received, offerId) == "Declined");
            Assert.NotEqual(-1, loser);
            Assert.Single(
                await buyers[loser].NotificationsAsync("OfferDeclined"),
                notification => notification.GetProperty("resourceId").GetGuid() == offerIds[loser]);
        }
    }

    /// <summary>
    /// Two sellers' deals have nothing in common, so one must not wait for the other: waiting is what let four sellers
    /// who accepted at once deadlock each other (#130). Here another seller's offer stays locked, as a deal in progress
    /// keeps it, while the accept runs.
    /// </summary>
    [SqlServerFact]
    public async Task AcceptOffer_WhenAnotherSellersOfferIsLocked_DoesNotWaitForIt()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var buyer = await Collector.RegisterAsync(Api, "buyer");
        var offerId = await buyer.MakeOfferAsync(await seller.AddBottleAsync());
        var otherSeller = await Collector.RegisterAsync(Api, "other-seller");
        var lockedOfferId = await buyer.MakeOfferAsync(await otherSeller.AddBottleAsync());

        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        HttpResponseMessage answer;

        // Rolled back at the end of the block: it only holds the lock.
        await using (await db.Database.BeginTransactionAsync())
        {
            await db.Offers
                .Where(o => o.Id == lockedOfferId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.Message, "locked"));

            var accept = AcceptAsync(seller, offerId);
            var first = await Task.WhenAny(accept, Task.Delay(TimeSpan.FromSeconds(10)));

            Assert.True(first == accept, "Accepting an offer waited for another seller's offer.");
            answer = await accept;
        }

        await CollectorApi.AssertSucceededAsync(answer);
    }

    /// <summary>
    /// Collectors make offers on a bottle at the moment the seller accepts another one (#130): the accept succeeds, and
    /// every offer is either made or refused because no bottle is left. An offer that was made is declined with the
    /// others, never left pending on the sold-out bottle (#151).
    /// </summary>
    [SqlServerFact]
    public async Task AcceptOffer_WhenOthersMakeOffersAtTheSameTime_NobodyGetsAnError()
    {
        const int rounds = 12;
        var seller = await Collector.RegisterAsync(Api, "seller");
        var buyer = await Collector.RegisterAsync(Api, "buyer");
        var others = await RegisterAsync("other-buyer", 6);

        for (var round = 1; round <= rounds; round++)
        {
            var bottleId = await seller.AddBottleAsync();
            var offerId = await buyer.MakeOfferAsync(bottleId);

            var accept = AcceptAsync(seller, offerId);
            var offers = await Task.WhenAll(others.Select(async (other, index) =>
            {
                // Spread over the few milliseconds an accept takes.
                await Task.Delay(index * 2);
                return await other.Client.PostAsJsonAsync("/api/offers", new { bottleId, offeredPrice = 100m, currency = "EUR" });
            }));

            await CollectorApi.AssertSucceededAsync(await accept);

            foreach (var offer in offers.Where(offer => offer.StatusCode != HttpStatusCode.OK))
            {
                Assert.Equal(HttpStatusCode.Conflict, offer.StatusCode);
                Assert.Equal("NoBottleLeft", (await offer.JsonAsync()).GetProperty("reason").GetString());
            }

            var pending = (await OffersAsync(seller, "received"))
                .Where(offer => offer.GetProperty("bottleId").GetGuid() == bottleId)
                .Count(offer => offer.GetProperty("status").GetString() == "Pending");
            Assert.True(pending == 0, $"Round {round}: {pending} offer(s) left pending on the sold-out bottle.");
        }
    }

    private async Task<List<Collector>> RegisterAsync(string purpose, int count)
    {
        var collectors = new List<Collector>();
        for (var number = 1; number <= count; number++)
            collectors.Add(await Collector.RegisterAsync(Api, $"{purpose}-{number}"));

        return collectors;
    }

    private static async Task<Guid> AddBottlesAsync(Collector seller, int quantity) =>
        await CollectorApi.IdAsync(await seller.Client.PostAsJsonAsync(
            "/api/bottles", new { name = CollectorApi.UniqueName("stack"), category = "Rum", quantity }));

    private static Task<HttpResponseMessage> AcceptAsync(Collector seller, Guid offerId) =>
        seller.Client.PatchAsync($"/api/offers/{offerId}/accept", content: null);

    private static async Task<List<JsonElement>> OffersAsync(Collector collector, string direction)
    {
        var response = await collector.Client.GetAsync($"/api/offers/{direction}");
        await CollectorApi.AssertSucceededAsync(response);
        return (await response.JsonAsync()).EnumerateArray().ToList();
    }

    private static string? Status(List<JsonElement> offers, Guid offerId) =>
        offers.Single(offer => offer.GetProperty("id").GetGuid() == offerId).GetProperty("status").GetString();
}
