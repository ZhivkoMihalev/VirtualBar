using VirtualBar.Domain.Common;
using VirtualBar.Domain.Enums;

namespace VirtualBar.Tests.Services;

public sealed class BadgeCatalogTests
{
    [Fact]
    public void All_ContainsEveryBadgeTypeExactlyOnce()
    {
        var allTypes = Enum.GetValues<BadgeType>();

        Assert.Equal(allTypes.Length, BadgeCatalog.All.Count);
        Assert.Equal(allTypes.Length, BadgeCatalog.All.Select(d => d.Type).Distinct().Count());
        foreach (var type in allTypes)
            Assert.Single(BadgeCatalog.All, d => d.Type == type);
    }

    [Fact]
    public void All_HasTwentyFourDefinitions()
    {
        Assert.Equal(24, BadgeCatalog.All.Count);
    }

    [Fact]
    public void All_EveryThresholdIsAtLeastOne()
    {
        Assert.All(BadgeCatalog.All, d => Assert.True(d.Threshold >= 1, $"{d.Type} has threshold {d.Threshold}"));
    }

    [Fact]
    public void ForTrigger_BottleAdded_ReturnsNineBottleCategoryAndLimitedDefinitions()
    {
        var defs = BadgeCatalog.ForTrigger(BadgeTrigger.BottleAdded);

        Assert.Equal(9, defs.Count);
        Assert.All(defs, d => Assert.Equal(BadgeTrigger.BottleAdded, d.Trigger));
        Assert.Equal(6, defs.Count(d => d.CountKind == BadgeCountKind.Bottles));
        Assert.Equal(2, defs.Count(d => d.CountKind == BadgeCountKind.Categories));
        Assert.Equal(1, defs.Count(d => d.CountKind == BadgeCountKind.LimitedBottles));
        Assert.Contains(defs, d => d.Type == BadgeType.FirstBottle);
        Assert.Contains(defs, d => d.Type == BadgeType.Collector100);
        Assert.Contains(defs, d => d.Type == BadgeType.Explorer5);
        Assert.Contains(defs, d => d.Type == BadgeType.LimitedHunter);
    }

    [Fact]
    public void ForTrigger_LikeReceived_ReturnsThreeLikeDefinitions()
    {
        var defs = BadgeCatalog.ForTrigger(BadgeTrigger.LikeReceived);

        Assert.Equal(3, defs.Count);
        Assert.All(defs, d =>
        {
            Assert.Equal(BadgeTrigger.LikeReceived, d.Trigger);
            Assert.Equal(BadgeCountKind.LikesReceived, d.CountKind);
        });
    }

    [Fact]
    public void ForTrigger_FollowerGained_ReturnsThreeFollowerDefinitions()
    {
        var defs = BadgeCatalog.ForTrigger(BadgeTrigger.FollowerGained);

        Assert.Equal(3, defs.Count);
        Assert.All(defs, d => Assert.Equal(BadgeCountKind.Followers, d.CountKind));
        Assert.Contains(defs, d => d.Type == BadgeType.FirstFollower);
        Assert.Contains(defs, d => d.Type == BadgeType.Popular10);
        Assert.Contains(defs, d => d.Type == BadgeType.Influencer50);
    }

    [Fact]
    public void ForTrigger_BottleListed_ReturnsFirstListingOnly()
    {
        var defs = BadgeCatalog.ForTrigger(BadgeTrigger.BottleListed);

        Assert.Single(defs);
        Assert.Equal(BadgeType.FirstListing, defs[0].Type);
        Assert.Equal(BadgeCountKind.ActiveListings, defs[0].CountKind);
        Assert.Equal(1, defs[0].Threshold);
    }

    [Fact]
    public void ForTrigger_OfferAccepted_ReturnsFirstSaleAndFirstPurchase()
    {
        var defs = BadgeCatalog.ForTrigger(BadgeTrigger.OfferAccepted);

        Assert.Equal(2, defs.Count);
        Assert.Contains(defs, d => d.Type == BadgeType.FirstSale && d.CountKind == BadgeCountKind.SalesAccepted);
        Assert.Contains(defs, d => d.Type == BadgeType.FirstPurchase && d.CountKind == BadgeCountKind.PurchasesAccepted);
    }

    [Fact]
    public void ForTrigger_ProductRequestApproved_ReturnsFirstCatalogProductOnly()
    {
        var defs = BadgeCatalog.ForTrigger(BadgeTrigger.ProductRequestApproved);

        Assert.Single(defs);
        Assert.Equal(BadgeType.FirstCatalogProduct, defs[0].Type);
        Assert.Equal(BadgeCountKind.ApprovedProductRequests, defs[0].CountKind);
        Assert.Equal(1, defs[0].Threshold);
    }

    /// <summary>The review badges of #125: 1, 10 and 50 reviews written, every one counted by the same kind.</summary>
    [Fact]
    public void ForTrigger_ReviewWritten_ReturnsTheThreeReviewBadges()
    {
        var defs = BadgeCatalog.ForTrigger(BadgeTrigger.ReviewWritten);

        Assert.Equal(3, defs.Count);
        Assert.All(defs, d => Assert.Equal(BadgeCountKind.ReviewsWritten, d.CountKind));
        Assert.Contains(defs, d => d.Type == BadgeType.FirstReview && d.Threshold == 1);
        Assert.Contains(defs, d => d.Type == BadgeType.Reviewer10 && d.Threshold == 10);
        Assert.Contains(defs, d => d.Type == BadgeType.Reviewer50 && d.Threshold == 50);
    }

    /// <summary>The auction badges of #215: 1 and 5 auctions sold, counted by the same kind.</summary>
    [Fact]
    public void ForTrigger_AuctionSold_ReturnsTheTwoAuctionBadges()
    {
        var defs = BadgeCatalog.ForTrigger(BadgeTrigger.AuctionSold);

        Assert.Equal(2, defs.Count);
        Assert.All(defs, d => Assert.Equal(BadgeCountKind.AuctionsSold, d.CountKind));
        Assert.Contains(defs, d => d.Type == BadgeType.FirstAuctionSold && d.Threshold == 1);
        Assert.Contains(defs, d => d.Type == BadgeType.Auctioneer5 && d.Threshold == 5);
    }

    [Fact]
    public void ForTrigger_EveryTrigger_ReturnsNonEmpty()
    {
        foreach (var trigger in Enum.GetValues<BadgeTrigger>())
            Assert.NotEmpty(BadgeCatalog.ForTrigger(trigger));
    }

    [Fact]
    public void ForTrigger_UnionOfAllTriggers_CoversAllTwentyFourDefinitionsExactlyOnce()
    {
        var union = Enum.GetValues<BadgeTrigger>()
            .SelectMany(BadgeCatalog.ForTrigger)
            .ToList();

        Assert.Equal(24, union.Count);
        Assert.Equal(24, union.Select(d => d.Type).Distinct().Count());
        Assert.Equal(
            BadgeCatalog.All.Select(d => d.Type).OrderBy(t => t),
            union.Select(d => d.Type).OrderBy(t => t));
    }
}
