using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using VirtualBar.Application.DTOs.Auctions;
using VirtualBar.Application.DTOs.Ratings;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Decorators;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;
using VirtualBar.Tests.Services.Pricing;
using static VirtualBar.Tests.Services.AuctionTestSupport;

namespace VirtualBar.Tests.Integration;

/// <summary>
/// An auction from start to the buyer's bar (#215): the seller starts it, two collectors bid, the job closes it, the
/// winner confirms receiving the lot and then adds it to their bar, and rates the seller. Like
/// <see cref="OfferDealFlowTests"/>, it wires the REAL <see cref="NotificationService"/> and <see cref="BadgeService"/>
/// behind their decorators, one graph per acting user, and the job's closer with no user, as the job's scope has. SQLite,
/// because every step is a conditional update.
/// </summary>
public sealed class AuctionFlowTests
{
    /// <summary>One request scope: the full service graph acting as a single user.</summary>
    private sealed record Scope(
        IAuctionService Auctions,
        IAuctionDealService Deals,
        IBottleService Bottles,
        IDealRatingService Ratings);

    /// <summary>A new request: its own context on the test's database, as each request has in production.</summary>
    private static Scope CreateScope(AppDbContext seeded, Guid userId, MutableTimeProvider clock, List<Mock<ILogger<BadgeService>>> badgeLoggers)
    {
        var db = OtherContext(seeded);
        var currentUser = CurrentUser(userId);
        var notifications = new NotificationValidationDecorator(new NotificationService(db, currentUser), db, currentUser);
        var badgeLogger = new Mock<ILogger<BadgeService>>();
        badgeLoggers.Add(badgeLogger);
        var badges = new BadgeValidationDecorator(new BadgeService(db, currentUser, notifications, badgeLogger.Object), db);
        var auctionOptions = Options.Create(new AuctionOptions());
        var ratingOptions = Options.Create(new DealRatingOptions());

        var auctions = new AuctionValidationDecorator(
            new AuctionService(db, currentUser, notifications, auctionOptions, ratingOptions, clock),
            db, currentUser, auctionOptions, clock);
        var deals = new AuctionDealValidationDecorator(
            new AuctionDealService(db, currentUser, notifications, badges, Mock.Of<IWebHostEnvironment>(),
                NullLogger<AuctionDealService>.Instance, auctionOptions, ratingOptions, clock),
            db, currentUser, clock);
        var bottles = new BottleValidationDecorator(
            new BottleService(db, currentUser, notifications, badges, Mock.Of<IProductRequestService>(),
                NullLogger<BottleService>.Instance, ratingOptions),
            db, currentUser);
        var ratings = new DealRatingValidationDecorator(
            new DealRatingService(db, currentUser, notifications, ratingOptions), db, currentUser, ratingOptions);

        return new Scope(auctions, deals, bottles, ratings);
    }

    /// <summary>The job's closer, in a scope with no user, as <c>AuctionCloseJob</c> builds it.</summary>
    private static AuctionCloser CreateCloser(AppDbContext seeded, MutableTimeProvider clock)
    {
        var db = OtherContext(seeded);
        var nobody = CurrentUser(null);
        return new AuctionCloser(
            db,
            new NotificationValidationDecorator(new NotificationService(db, nobody), db, nobody),
            Options.Create(new AuctionOptions()),
            clock,
            NullLogger<AuctionCloser>.Instance);
    }

    private static void AssertNoBadgeEngineErrors(Mock<ILogger<BadgeService>> logger) =>
        logger.Verify(
            l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception>(),
                (Func<It.IsAnyType, Exception?, string>)It.IsAny<object>()),
            Times.Never);

    private static async Task<List<NotificationType>> NotificationsOfAsync(AppDbContext db, Guid userId)
    {
        await using var check = OtherContext(db);
        return await check.Notifications.Where(n => n.UserId == userId).Select(n => n.Type).ToListAsync();
    }

    private static async Task<List<BadgeType>> BadgesOfAsync(AppDbContext db, Guid userId)
    {
        await using var check = OtherContext(db);
        return await check.UserBadges.Where(b => b.UserId == userId).Select(b => b.Badge).ToListAsync();
    }

    /// <summary>
    /// The whole auction of two bottles: the wish list hears of the start, the outbid bidder of the higher bid, the job
    /// ends it, the confirmation completes the deal with its badges and leaves the lot hidden, and the add puts both
    /// bottles in the winner's bar, which tells their followers and awards their first bottle.
    /// </summary>
    [Fact]
    public async Task AnAuction_FromStartToTheWinnersBar_NotifiesEverySideAndAwardsTheBadges()
    {
        await using var db = CreateSqliteDbContext();
        // Real time, not the tests' fixed day: the rating window is measured against the system clock.
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        var seller = SeedUser(db, "Seller");
        var winner = SeedUser(db, "Winner");
        var outbid = SeedUser(db, "Outbid");
        var wisher = SeedUser(db, "Wisher");
        var follower = SeedUser(db, "Follower");
        SeedFollow(db, follower.Id, winner.Id);
        var product = SeedProduct(db);
        var lagavulin = SeedBottle(db, seller.Id, productId: product.Id, withPhoto: true);
        var ardbeg = SeedBottle(db, seller.Id, name: "Ardbeg 10", quantity: 2, withPhoto: true);
        db.WishListItems.Add(new WishListItem { UserId = wisher.Id, ProductId = product.Id });
        db.SaveChanges();
        var badgeLoggers = new List<Mock<ILogger<BadgeService>>>();
        Scope As(AppUser user) => CreateScope(db, user.Id, clock, badgeLoggers);

        // 1. The seller starts an auction of one Lagavulin and one of the two Ardbegs: the bar tags both entries.
        var started = await As(seller).Auctions.StartAsync(new StartAuctionRequest
        {
            Title = "Islay pair",
            Currency = "EUR",
            StartingPrice = 100m,
            DurationDays = 3,
            Items = [new AuctionItemRequest { BottleId = lagavulin.Id, Quantity = 1 }, new AuctionItemRequest { BottleId = ardbeg.Id, Quantity = 1 }],
            AcceptLegalNotice = true,
        }, CancellationToken.None);
        Assert.True(started.Success, started.Error);
        var auctionId = started.Data!.Id;
        Assert.Equal([NotificationType.AuctionWishListMatch], await NotificationsOfAsync(db, wisher.Id));
        var sellersBar = (await As(outbid).Bottles.GetBottlesByUserAsync(seller.Id, CancellationToken.None)).Data!;
        Assert.All(sellersBar, b => Assert.Equal(auctionId, b.AuctionId));

        // 2. Two collectors bid; the first is outbid.
        var first = await As(outbid).Auctions.PlaceBidAsync(auctionId, new PlaceBidRequest { Amount = 100m }, CancellationToken.None);
        Assert.True(first.Success, first.Error);
        clock.Advance(TimeSpan.FromHours(1));
        var second = await As(winner).Auctions.PlaceBidAsync(
            auctionId, new PlaceBidRequest { Amount = first.Data!.NextMinimumBid }, CancellationToken.None);
        Assert.True(second.Success, second.Error);
        var price = first.Data.NextMinimumBid;
        Assert.Contains(NotificationType.AuctionOutbid, await NotificationsOfAsync(db, outbid.Id));

        // 3. The job closes the auction once it has ended: the winner's deal awaits receipt.
        clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(1, await CreateCloser(db, clock).CloseEndedAsync(CancellationToken.None));
        var deal = (await As(winner).Auctions.GetAsync(auctionId, CancellationToken.None)).Data!.Deal!;
        Assert.Equal((AuctionDealStatus.AwaitingReceipt, price), (deal.Status, deal.Price));
        Assert.Contains(NotificationType.AuctionWon, await NotificationsOfAsync(db, winner.Id));
        Assert.Contains(NotificationType.AuctionLost, await NotificationsOfAsync(db, outbid.Id));
        Assert.Contains(NotificationType.AuctionEnded, await NotificationsOfAsync(db, seller.Id));

        // 4. The winner confirms receipt: the deal is complete, both sides earn their deal badges, and the lot waits
        //    hidden until the winner decides about their bar.
        clock.Advance(TimeSpan.FromDays(2));
        var confirmed = await As(winner).Deals.ConfirmReceiptAsync(deal.Id, CancellationToken.None);
        Assert.True(confirmed.Success, confirmed.Error);
        Assert.Empty((await As(winner).Bottles.GetBottlesByUserAsync(winner.Id, CancellationToken.None)).Data!);
        var keptBySeller = Assert.Single((await As(seller).Bottles.GetBottlesByUserAsync(seller.Id, CancellationToken.None)).Data!);
        Assert.Equal(("Ardbeg 10", 1, null), (keptBySeller.Name, keptBySeller.Quantity, keptBySeller.AuctionId));
        Assert.Contains(NotificationType.AuctionSaleCompleted, await NotificationsOfAsync(db, seller.Id));
        Assert.Contains(NotificationType.AuctionAddToBarOffered, await NotificationsOfAsync(db, winner.Id));
        Assert.Equal(
            [BadgeType.FirstSale, BadgeType.FirstAuctionSold],
            (await BadgesOfAsync(db, seller.Id)).Order());
        Assert.Equal([BadgeType.FirstPurchase], await BadgesOfAsync(db, winner.Id));

        // 5. The winner adds the lot: both bottles join their bar, their follower hears of it, and the first bottle counts.
        var added = await As(winner).Deals.AddToBarAsync(deal.Id, CancellationToken.None);
        Assert.True(added.Success, added.Error);
        var winnersBar = (await As(winner).Bottles.GetBottlesByUserAsync(winner.Id, CancellationToken.None)).Data!;
        Assert.Equal(["Ardbeg 10", "Lagavulin 16"], winnersBar.Select(b => b.Name).Order());
        Assert.Equal([NotificationType.NewBottleFromFollowing], await NotificationsOfAsync(db, follower.Id));
        Assert.Contains(BadgeType.FirstBottle, await BadgesOfAsync(db, winner.Id));

        // 6. The winner rates the seller: the seller hears of it, and the auction page shows the winner their rating.
        var rated = await As(winner).Ratings.RateAuctionDealAsync(deal.Id, new RateDealRequest { Stars = 5 }, CancellationToken.None);
        Assert.True(rated.Success, rated.Error);
        Assert.Contains(NotificationType.AuctionDealRated, await NotificationsOfAsync(db, seller.Id));
        var page = (await As(winner).Auctions.GetAsync(auctionId, CancellationToken.None)).Data!;
        Assert.Equal((5, false), (page.Deal!.MyRating!.Stars, page.Deal.MyRating.IsShown));

        Assert.All(badgeLoggers, AssertNoBadgeEngineErrors);
    }
}
