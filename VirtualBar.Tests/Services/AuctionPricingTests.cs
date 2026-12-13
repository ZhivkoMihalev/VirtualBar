using VirtualBar.Application.Common;

namespace VirtualBar.Tests.Services;

/// <summary>The arithmetic of a bid (#215).</summary>
public sealed class AuctionPricingTests
{
    [Theory]
    [InlineData(100, 5, 5)]
    [InlineData(210, 5, 11)]
    [InlineData(10, 5, 1)]
    [InlineData(0.01, 5, 1)]
    [InlineData(1000, 1, 10)]
    public void AutomaticIncrement_RoundsUpAndIsAtLeastOne(decimal price, int percent, decimal expected)
    {
        Assert.Equal(expected, AuctionPricing.AutomaticIncrement(price, percent));
    }

    [Fact]
    public void Increment_WhenTheSellerSetOne_UsesIt()
    {
        Assert.Equal(7m, AuctionPricing.Increment(100m, 200m, 7m, 5));
    }

    [Fact]
    public void Increment_WhenAutomatic_FollowsTheCurrentPriceOrTheStartingPrice()
    {
        Assert.Equal(10m, AuctionPricing.Increment(100m, 200m, null, 5));
        Assert.Equal(5m, AuctionPricing.Increment(100m, null, null, 5));
    }

    [Fact]
    public void NextMinimumBid_BeforeTheFirstBid_IsTheStartingPrice()
    {
        Assert.Equal(100m, AuctionPricing.NextMinimumBid(100m, null, 7m, 5));
    }

    [Fact]
    public void NextMinimumBid_AfterABid_IsThePriceAndTheIncrement()
    {
        Assert.Equal(221m, AuctionPricing.NextMinimumBid(100m, 210m, null, 5));
        Assert.Equal(220m, AuctionPricing.NextMinimumBid(100m, 210m, 10m, 5));
    }

    /// <summary>The bound agrees with the minimum for every price in cents up to 300, at several percentages.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(17)]
    [InlineData(50)]
    public void HighestPriceClearedAutomatically_AgreesWithTheMinimumForEveryPrice(int percent)
    {
        foreach (var amount in new[] { 0.5m, 1m, 1.01m, 2m, 50m, 105m, 220.99m, 221m, 300m })
        {
            var bound = AuctionPricing.HighestPriceClearedAutomatically(amount, percent);

            for (var cents = 1; cents <= 30_000; cents++)
            {
                var price = cents / 100m;
                var clears = amount >= AuctionPricing.NextMinimumBid(1m, price, null, percent);
                Assert.True(clears == (price <= bound), $"amount {amount}, price {price}, percent {percent}, bound {bound}");
            }
        }
    }

    [Fact]
    public void HighestPriceClearedAutomatically_WhenTheAmountReachesNoPrice_IsZero()
    {
        Assert.Equal(0m, AuctionPricing.HighestPriceClearedAutomatically(1m, 5));
    }

    [Fact]
    public void HighestPriceClearedAutomatically_ForTheSpecExample_Is210()
    {
        // 210 + 5 % of 210 rounded up (11) is 221: a bid of 221 clears 210, and 210.01 would need 222.
        Assert.Equal(210m, AuctionPricing.HighestPriceClearedAutomatically(221m, 5));
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(10.5, true)]
    [InlineData(10.25, true)]
    [InlineData(10.251, false)]
    public void IsWholeCents_RefusesFractionsOfACent(decimal amount, bool expected)
    {
        Assert.Equal(expected, AuctionPricing.IsWholeCents(amount));
    }
}
