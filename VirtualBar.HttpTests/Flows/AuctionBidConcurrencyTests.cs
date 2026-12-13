using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VirtualBar.Application.Common;
using VirtualBar.HttpTests.Support;

namespace VirtualBar.HttpTests.Flows;

/// <summary>
/// Bids sent at the same moment (#215). Each bid is decided by one conditional update against the price the row holds
/// when it runs, so two bids can never pass the same minimum and a bid that clears the minimum is never refused. Only
/// SQL Server locks the row the way production does; the SQLite tests of the service decide one bid after the other.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AuctionBidConcurrencyTests(ApiHosts hosts)
{
    private const int Bidders = 5;

    private const int BidsPerRound = 20;

    private const int Rounds = 3;

    /// <summary>The <c>Auctions:DefaultIncrementPercent</c> of <c>appsettings.json</c>, for an auction without its own increment.</summary>
    private const int DefaultIncrementPercent = 5;

    private const decimal StartingPrice = 100m;

    private ApiFactory Api => hosts.ConfirmationOff;

    /// <summary>
    /// Twenty bids 5 apart from five collectors, all at once, with an increment of 10 or the automatic one: many collide.
    /// Every answer is a bid placed or refused for being too low, never an error, and the auction ends up exactly as
    /// the accepted bids say, each clearing the one before it.
    /// </summary>
    [SqlServerTheory]
    [InlineData(10)]
    [InlineData(null)]
    public async Task PlaceBid_WhenBidsCollide_AcceptsOnlyBidsThatClearThePriceTheyMeet(int? increment)
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var bidders = new List<Collector>();
        for (var number = 1; number <= Bidders; number++)
            bidders.Add(await Collector.RegisterAsync(Api, $"bidder-{number}"));

        decimal? minIncrement = increment;

        for (var round = 1; round <= Rounds; round++)
        {
            var bottleId = await seller.AddBottleAsync();
            await seller.UploadPhotoAsync(bottleId);
            var auctionId = await CollectorApi.IdAsync(await seller.Client.PostAsJsonAsync(
                "/api/auctions", AuctionApi.StartRequest(minIncrement, bottleId)));

            // Amounts 100, 105, … 195 in a random order, each from one bidder in turn.
            var bids = Enumerable.Range(0, BidsPerRound)
                .Select(index => StartingPrice + 5m * index)
                .OrderBy(_ => Random.Shared.Next())
                .Select((amount, index) => (Amount: amount, Bidder: bidders[index % Bidders]))
                .ToList();

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var sent = bids.Select(async bid =>
            {
                await gate.Task;
                return await bid.Bidder.Client.PostAsJsonAsync($"/api/auctions/{auctionId}/bids", new { amount = bid.Amount });
            }).ToList();
            gate.SetResult();
            var answers = await Task.WhenAll(sent);

            var accepted = new List<(decimal Amount, Collector Bidder)>();
            var refused = new List<decimal>();
            for (var index = 0; index < answers.Length; index++)
            {
                var answer = answers[index];
                var body = await answer.JsonAsync();

                switch (answer.StatusCode)
                {
                    case HttpStatusCode.OK:
                        accepted.Add(bids[index]);
                        break;
                    case HttpStatusCode.BadRequest:
                        Assert.Equal("BidTooLow", body.GetProperty("reason").GetString());
                        refused.Add(bids[index].Amount);
                        break;
                    case HttpStatusCode.Conflict:
                        // The database refused it: the 409 carries the auction as it stood.
                        Assert.Equal("BidTooLow", body.GetProperty("reason").GetString());
                        Assert.Equal(auctionId, body.GetProperty("auction").GetProperty("id").GetGuid());
                        refused.Add(bids[index].Amount);
                        break;
                    default:
                        Assert.Fail($"Round {round}: a bid of {bids[index].Amount} answered {(int)answer.StatusCode}: {body}");
                        break;
                }
            }

            Assert.NotEmpty(accepted);
            var amounts = accepted.Select(bid => bid.Amount).Order().ToList();

            // Each accepted bid cleared the one before it: no two passed the same minimum.
            Assert.True(amounts[0] >= StartingPrice, $"Round {round}: the first bid {amounts[0]} is below the starting price.");
            for (var index = 1; index < amounts.Count; index++)
            {
                var minimum = AuctionPricing.NextMinimumBid(StartingPrice, amounts[index - 1], minIncrement, DefaultIncrementPercent);
                Assert.True(amounts[index] >= minimum,
                    $"Round {round}: {amounts[index]} was accepted after {amounts[index - 1]}, below the minimum {minimum}.");
            }

            // Each refused bid was too low for a price the auction really had.
            foreach (var amount in refused)
                Assert.True(
                    amounts.Any(price => amount < AuctionPricing.NextMinimumBid(StartingPrice, price, minIncrement, DefaultIncrementPercent)),
                    $"Round {round}: {amount} was refused, yet it cleared every price the auction had ({string.Join(", ", amounts)}).");

            // The auction holds exactly the accepted bids, the highest one leading.
            var auction = await (await seller.Client.GetAsync($"/api/auctions/{auctionId}")).JsonAsync();
            Assert.Equal(amounts[^1], auction.GetProperty("currentPrice").GetDecimal());
            Assert.Equal(amounts.Count, auction.GetProperty("bidsCount").GetInt32());
            Assert.Equal(amounts, auction.GetProperty("bids").EnumerateArray().Select(bid => bid.GetProperty("amount").GetDecimal()).Order());

            var leader = accepted.Single(bid => bid.Amount == amounts[^1]).Bidder;
            foreach (var bidder in bidders)
            {
                var view = await (await bidder.Client.GetAsync($"/api/auctions/{auctionId}")).JsonAsync();
                Assert.Equal(bidder == leader, view.GetProperty("isLeading").GetBoolean());
            }
        }
    }
}
