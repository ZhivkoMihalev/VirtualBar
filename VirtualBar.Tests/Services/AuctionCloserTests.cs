using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;
using VirtualBar.Tests.Services.Pricing;
using static VirtualBar.Tests.Services.AuctionTestSupport;

namespace VirtualBar.Tests.Services;

/// <summary>
/// <see cref="AuctionCloser"/> (#215) on SQLite: closing, the ending-soon notice and the deadlines of a deal, each decided
/// by a conditional update so a second instance of the job changes and sends nothing.
/// </summary>
public sealed class AuctionCloserTests
{
    private static AuctionCloser CreateCloser(
        AppDbContext db,
        MutableTimeProvider? clock = null,
        INotificationService? notificationService = null,
        ILogger<AuctionCloser>? logger = null) =>
        new(
            db,
            notificationService ?? Mock.Of<INotificationService>(),
            Options.Create(new AuctionOptions()),
            clock ?? Clock(),
            logger ?? new ListLogger<AuctionCloser>());

    private static DateTime Now => Start.UtcDateTime;

    /// <summary>A seller, a bottle of 3 with 2 in an auction that ended a minute ago, and two bidders.</summary>
    private static (AppUser Seller, Bottle Bottle, Auction Auction, AppUser Leader, AppUser Other) SeedEndedWithBids(
        AppDbContext db, decimal currentPrice, decimal? reservePrice)
    {
        var seller = SeedUser(db, "Seller");
        var leader = SeedUser(db, "Leader");
        var other = SeedUser(db, "Other");
        var bottle = SeedBottle(db, seller.Id, quantity: 3, reservedQuantity: 2);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 2)], title: "The lot", currentPrice: currentPrice,
            leadingBidderId: leader.Id, bidsCount: 2, reservePrice: reservePrice, endsAt: Now.AddMinutes(-1));
        SeedBid(db, auction.Id, other.Id, 120m);
        SeedBid(db, auction.Id, leader.Id, currentPrice);
        return (seller, bottle, auction, leader, other);
    }

    // ---------- CloseEndedAsync ----------

    [Fact]
    public async Task CloseEndedAsync_WhenTheReserveIsExactlyMet_SellsToTheLeaderAndKeepsTheBottlesReserved()
    {
        await using var db = CreateSqliteDbContext();
        var (seller, bottle, auction, leader, other) = SeedEndedWithBids(db, currentPrice: 150m, reservePrice: 150m);
        var notifications = new Mock<INotificationService>();

        var closed = await CreateCloser(db, notificationService: notifications.Object).CloseEndedAsync(CancellationToken.None);

        Assert.Equal(1, closed);
        await using var check = OtherContext(db);
        var stored = await check.Auctions.SingleAsync();
        Assert.Equal(AuctionStatus.Sold, stored.Status);
        Assert.Equal(Now, stored.EndedAt);
        var deal = await check.AuctionDeals.SingleAsync();
        Assert.Equal((auction.Id, leader.Id, 150m), (deal.AuctionId, deal.BuyerId, deal.Price));
        Assert.Equal(AuctionDealStatus.AwaitingReceipt, deal.Status);
        Assert.Equal(Now, deal.AcceptedAt);
        Assert.Equal(Now, deal.CreatedAt);
        Assert.Equal(2, (await check.Bottles.SingleAsync(b => b.Id == bottle.Id)).ReservedQuantity);
        notifications.Verify(n => n.CreateBulkAsActorAsync(seller.Id, It.Is<IEnumerable<Guid>>(ids => Same(ids, leader.Id)),
            NotificationType.AuctionWon, auction.Id, "The lot", It.IsAny<CancellationToken>()), Times.Once);
        notifications.Verify(n => n.CreateBulkAsActorAsync(seller.Id, It.Is<IEnumerable<Guid>>(ids => Same(ids, other.Id)),
            NotificationType.AuctionLost, auction.Id, "The lot", It.IsAny<CancellationToken>()), Times.Once);
        notifications.Verify(n => n.CreateSystemAsync(seller.Id, NotificationType.AuctionEnded, auction.Id, "The lot",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CloseEndedAsync_WhenTheReserveIsOneCentShort_ClosesUnsoldAndFreesTheBottles()
    {
        await using var db = CreateSqliteDbContext();
        var (seller, bottle, auction, leader, other) = SeedEndedWithBids(db, currentPrice: 149.99m, reservePrice: 150m);
        var notifications = new Mock<INotificationService>();

        var closed = await CreateCloser(db, notificationService: notifications.Object).CloseEndedAsync(CancellationToken.None);

        Assert.Equal(1, closed);
        await using var check = OtherContext(db);
        var stored = await check.Auctions.SingleAsync();
        Assert.Equal(AuctionStatus.Unsold, stored.Status);
        Assert.Equal(Now, stored.EndedAt);
        Assert.False(await check.AuctionDeals.AnyAsync());
        var freed = await check.Bottles.SingleAsync(b => b.Id == bottle.Id);
        Assert.Equal((3, 0, false), (freed.Quantity, freed.ReservedQuantity, freed.IsDeleted));
        notifications.Verify(n => n.CreateBulkAsActorAsync(It.IsAny<Guid>(), It.IsAny<IEnumerable<Guid>>(),
            NotificationType.AuctionWon, It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        notifications.Verify(n => n.CreateBulkAsActorAsync(seller.Id, It.Is<IEnumerable<Guid>>(ids => Same(ids, leader.Id, other.Id)),
            NotificationType.AuctionLost, auction.Id, "The lot", It.IsAny<CancellationToken>()), Times.Once);
        notifications.Verify(n => n.CreateSystemAsync(seller.Id, NotificationType.AuctionEnded, auction.Id, "The lot",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CloseEndedAsync_WhenThereIsNoReserve_SellsToTheLeader()
    {
        await using var db = CreateSqliteDbContext();
        var (_, _, _, leader, _) = SeedEndedWithBids(db, currentPrice: 101m, reservePrice: null);

        var closed = await CreateCloser(db).CloseEndedAsync(CancellationToken.None);

        Assert.Equal(1, closed);
        await using var check = OtherContext(db);
        Assert.Equal(AuctionStatus.Sold, (await check.Auctions.SingleAsync()).Status);
        Assert.Equal(leader.Id, (await check.AuctionDeals.SingleAsync()).BuyerId);
    }

    [Fact]
    public async Task CloseEndedAsync_WhenNobodyBid_ClosesUnsoldAndTellsOnlyTheSeller()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, quantity: 1, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], endsAt: Now);
        var notifications = new Mock<INotificationService>();

        var closed = await CreateCloser(db, notificationService: notifications.Object).CloseEndedAsync(CancellationToken.None);

        Assert.Equal(1, closed);
        await using var check = OtherContext(db);
        Assert.Equal(AuctionStatus.Unsold, (await check.Auctions.SingleAsync()).Status);
        Assert.Equal(0, (await check.Bottles.SingleAsync()).ReservedQuantity);
        notifications.Verify(n => n.CreateBulkAsActorAsync(seller.Id, It.Is<IEnumerable<Guid>>(ids => !ids.Any()),
            NotificationType.AuctionLost, auction.Id, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
        notifications.Verify(n => n.CreateSystemAsync(seller.Id, NotificationType.AuctionEnded, auction.Id, It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CloseEndedAsync_LeavesRunningClosedAndDeletedAuctionsAlone()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var running = SeedAuction(db, seller.Id, [], endsAt: Now.AddSeconds(1));
        var cancelled = SeedAuction(db, seller.Id, [], endsAt: Now.AddMinutes(-5), status: AuctionStatus.Cancelled);
        var deleted = SeedAuction(db, seller.Id, [], endsAt: Now.AddMinutes(-5), isDeleted: true);
        var notifications = new Mock<INotificationService>();

        var closed = await CreateCloser(db, notificationService: notifications.Object).CloseEndedAsync(CancellationToken.None);

        Assert.Equal(0, closed);
        await using var check = OtherContext(db);
        Assert.Equal(AuctionStatus.Active, (await check.Auctions.SingleAsync(a => a.Id == running.Id)).Status);
        Assert.Equal(AuctionStatus.Cancelled, (await check.Auctions.SingleAsync(a => a.Id == cancelled.Id)).Status);
        Assert.Equal(AuctionStatus.Active, (await check.Auctions.SingleAsync(a => a.Id == deleted.Id)).Status);
        Assert.Empty(notifications.Invocations);
    }

    [Fact]
    public async Task CloseEndedAsync_WhenMoreThanABatchEnded_ClosesTheOldestHundred()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var newest = SeedAuction(db, seller.Id, [], endsAt: Now.AddMinutes(-1));
        for (var i = 0; i < AuctionCloser.BatchSize; i++)
            SeedAuction(db, seller.Id, [], endsAt: Now.AddMinutes(-10 - i));

        var closed = await CreateCloser(db).CloseEndedAsync(CancellationToken.None);

        Assert.Equal(AuctionCloser.BatchSize, closed);
        await using var check = OtherContext(db);
        Assert.Equal(AuctionStatus.Active, (await check.Auctions.SingleAsync(a => a.Id == newest.Id)).Status);
        Assert.Equal(AuctionCloser.BatchSize, await check.Auctions.CountAsync(a => a.Status == AuctionStatus.Unsold));
    }

    [Fact]
    public async Task CloseEndedAsync_WhenTwoClosersCloseOneAuction_MakesOneDealAndSendsOneSetOfNotifications()
    {
        var firstNotifications = new Mock<INotificationService>();
        var secondNotifications = new Mock<INotificationService>();
        var firstClosed = 0;

        // The other instance closes the auction after this one read it, before this one's transaction starts.
        await using var db = CreateSqliteDbContext();
        var (_, _, _, leader, _) = SeedEndedWithBids(db, currentPrice: 150m, reservePrice: null);
        await using var racing = OtherContext(db, new BeforeTransactionInterceptor(async connection =>
        {
            await using var first = ContextOn(connection);
            firstClosed = await CreateCloser(first, notificationService: firstNotifications.Object).CloseEndedAsync(CancellationToken.None);
        }));

        var secondClosed = await CreateCloser(racing, notificationService: secondNotifications.Object).CloseEndedAsync(CancellationToken.None);

        Assert.Equal((1, 0), (firstClosed, secondClosed));
        await using var check = OtherContext(db);
        Assert.Equal(leader.Id, (await check.AuctionDeals.SingleAsync()).BuyerId);
        Assert.Equal(AuctionStatus.Sold, (await check.Auctions.SingleAsync()).Status);
        Assert.Equal(3, firstNotifications.Invocations.Count);
        Assert.Empty(secondNotifications.Invocations);
    }

    [Fact]
    public async Task CloseEndedAsync_WhenAnotherCloserClosedItUnsold_SendsNothing()
    {
        var secondNotifications = new Mock<INotificationService>();

        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, quantity: 1, reservedQuantity: 1);
        SeedAuction(db, seller.Id, [(bottle.Id, 1)], endsAt: Now.AddMinutes(-1));
        await using var racing = OtherContext(db, new BeforeTransactionInterceptor(async connection =>
        {
            await using var first = ContextOn(connection);
            await CreateCloser(first).CloseEndedAsync(CancellationToken.None);
        }));

        var closed = await CreateCloser(racing, notificationService: secondNotifications.Object).CloseEndedAsync(CancellationToken.None);

        Assert.Equal(0, closed);
        await using var check = OtherContext(db);
        Assert.Equal(AuctionStatus.Unsold, (await check.Auctions.SingleAsync()).Status);
        Assert.Equal(0, (await check.Bottles.SingleAsync()).ReservedQuantity);
        Assert.Empty(secondNotifications.Invocations);
    }

    [Fact]
    public async Task CloseEndedAsync_WhenOneAuctionFails_LogsItRollsItBackAndClosesTheOthers()
    {
        var logger = new ListLogger<AuctionCloser>();
        await using var db = CreateSqliteDbContext();
        var (_, _, failing, _, _) = SeedEndedWithBids(db, currentPrice: 150m, reservePrice: null);
        var seller = SeedUser(db, "Second seller");
        var second = SeedAuction(db, seller.Id, [], endsAt: Now.AddSeconds(-1));
        await using var throwing = OtherContext(db, new BeforeCommandInterceptor(
            "INSERT INTO \"AuctionDeals\"", _ => throw new InvalidOperationException("The database is gone.")));

        var closed = await CreateCloser(throwing, logger: logger).CloseEndedAsync(CancellationToken.None);

        Assert.Equal(1, closed);
        await using var check = OtherContext(db);
        Assert.Equal(AuctionStatus.Active, (await check.Auctions.SingleAsync(a => a.Id == failing.Id)).Status);
        Assert.False(await check.AuctionDeals.AnyAsync());
        Assert.Equal(AuctionStatus.Unsold, (await check.Auctions.SingleAsync(a => a.Id == second.Id)).Status);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains(failing.Id.ToString(), entry.Message);
        Assert.IsType<InvalidOperationException>(entry.Exception!.InnerException);
        Assert.Empty(throwing.ChangeTracker.Entries());
    }

    [Fact]
    public async Task CloseEndedAsync_WhenCancelledMidBatch_Throws()
    {
        await using var db = CreateSqliteDbContext();
        SeedEndedWithBids(db, currentPrice: 150m, reservePrice: null);
        await using var throwing = OtherContext(db, new BeforeCommandInterceptor(
            "INSERT INTO \"AuctionDeals\"", _ => throw new OperationCanceledException()));

        await Assert.ThrowsAsync<OperationCanceledException>(() => CreateCloser(throwing).CloseEndedAsync(CancellationToken.None));
    }

    // ---------- SendEndingSoonAsync ----------

    [Fact]
    public async Task SendEndingSoonAsync_WhenAnAuctionEndsWithinTheHour_TellsEachBidderAndWatcherOnce()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bidderWatching = SeedUser(db, "Bidder watching");
        var watcher = SeedUser(db, "Watcher");
        var auction = SeedAuction(db, seller.Id, [], title: "The lot", endsAt: Now.AddMinutes(60));
        SeedBid(db, auction.Id, bidder.Id, 100m);
        SeedBid(db, auction.Id, bidderWatching.Id, 110m);
        SeedBid(db, auction.Id, bidder.Id, 120m);
        SeedWatch(db, auction.Id, bidderWatching.Id);
        SeedWatch(db, auction.Id, watcher.Id);
        var notifications = new Mock<INotificationService>();

        var sent = await CreateCloser(db, notificationService: notifications.Object).SendEndingSoonAsync(CancellationToken.None);

        Assert.Equal(1, sent);
        await using var check = OtherContext(db);
        Assert.Equal(Now, (await check.Auctions.SingleAsync()).EndingSoonSentAt);
        notifications.Verify(n => n.CreateBulkAsActorAsync(seller.Id,
            It.Is<IEnumerable<Guid>>(ids => Same(ids, bidder.Id, bidderWatching.Id, watcher.Id)),
            NotificationType.AuctionEndingSoon, auction.Id, "The lot", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SendEndingSoonAsync_WhenTheNoticeWasSent_DoesNotSendItAgainEvenAfterTheEndMoved()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var watcher = SeedUser(db, "Watcher");
        var auction = SeedAuction(db, seller.Id, [], endsAt: Now.AddMinutes(30));
        SeedWatch(db, auction.Id, watcher.Id);
        var clock = Clock();
        var notifications = new Mock<INotificationService>();
        var closer = CreateCloser(db, clock, notifications.Object);
        await closer.SendEndingSoonAsync(CancellationToken.None);

        // A late bid moves the end; the notice was sent for this auction already.
        await db.Auctions.ExecuteUpdateAsync(s => s.SetProperty(a => a.EndsAt, Now.AddMinutes(45)));
        clock.Advance(TimeSpan.FromMinutes(40));
        var sentAgain = await closer.SendEndingSoonAsync(CancellationToken.None);

        Assert.Equal(0, sentAgain);
        Assert.Single(notifications.Invocations);
    }

    [Fact]
    public async Task SendEndingSoonAsync_LeavesAuctionsOutsideTheWindowClosedOrDeletedAlone()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        SeedAuction(db, seller.Id, [], endsAt: Now.AddMinutes(61));
        SeedAuction(db, seller.Id, [], endsAt: Now);
        SeedAuction(db, seller.Id, [], endsAt: Now.AddMinutes(10), status: AuctionStatus.Cancelled);
        SeedAuction(db, seller.Id, [], endsAt: Now.AddMinutes(10), isDeleted: true);
        var notifications = new Mock<INotificationService>();

        var sent = await CreateCloser(db, notificationService: notifications.Object).SendEndingSoonAsync(CancellationToken.None);

        Assert.Equal(0, sent);
        await using var check = OtherContext(db);
        Assert.True(await check.Auctions.AllAsync(a => a.EndingSoonSentAt == null));
        Assert.Empty(notifications.Invocations);
    }

    [Fact]
    public async Task SendEndingSoonAsync_WhenAnotherInstanceSentItFirst_SendsNothing()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var watcher = SeedUser(db, "Watcher");
        var auction = SeedAuction(db, seller.Id, [], endsAt: Now.AddMinutes(30));
        SeedWatch(db, auction.Id, watcher.Id);
        var firstNotifications = new Mock<INotificationService>();
        var secondNotifications = new Mock<INotificationService>();
        await using var racing = OtherContext(db, new BeforeCommandInterceptor("UPDATE \"Auctions\"", async connection =>
        {
            await using var first = ContextOn(connection);
            await CreateCloser(first, notificationService: firstNotifications.Object).SendEndingSoonAsync(CancellationToken.None);
        }));

        var sent = await CreateCloser(racing, notificationService: secondNotifications.Object).SendEndingSoonAsync(CancellationToken.None);

        Assert.Equal(0, sent);
        Assert.Single(firstNotifications.Invocations);
        Assert.Empty(secondNotifications.Invocations);
    }

    // ---------- ExpireDecisionsAsync ----------

    [Fact]
    public async Task ExpireDecisionsAsync_WhenALotOfferWasNotAnsweredInTime_ExpiresItAndTellsTheSeller()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var waiting = SeedUser(db, "Waiting");
        var auction = SeedAuction(db, seller.Id, [], title: "The lot", status: AuctionStatus.Sold);
        var other = SeedAuction(db, seller.Id, [], status: AuctionStatus.Sold);
        var offered = SeedDeal(db, auction.Id, bidder.Id, 90m, AuctionDealStatus.Offered, answerDueAt: Now);
        var stillOpen = SeedDeal(db, other.Id, waiting.Id, 90m, AuctionDealStatus.Offered, answerDueAt: Now.AddMinutes(1));
        var notifications = new Mock<INotificationService>();

        var expired = await CreateCloser(db, notificationService: notifications.Object).ExpireDecisionsAsync(CancellationToken.None);

        Assert.Equal(1, expired);
        await using var check = OtherContext(db);
        var stored = await check.AuctionDeals.SingleAsync(d => d.Id == offered.Id);
        Assert.Equal(AuctionDealStatus.Expired, stored.Status);
        Assert.Equal(Now.AddHours(48), stored.SellerDecisionDueAt);
        Assert.Null(stored.SellerDecidedAt);
        Assert.Equal(AuctionDealStatus.Offered, (await check.AuctionDeals.SingleAsync(d => d.Id == stillOpen.Id)).Status);
        notifications.Verify(n => n.CreateBulkAsActorAsync(bidder.Id, It.Is<IEnumerable<Guid>>(ids => Same(ids, seller.Id)),
            NotificationType.AuctionLotOfferAnswered, auction.Id, "The lot", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Single(notifications.Invocations);
    }

    [Theory]
    [InlineData(AuctionDealStatus.Cancelled)]
    [InlineData(AuctionDealStatus.Declined)]
    [InlineData(AuctionDealStatus.Expired)]
    public async Task ExpireDecisionsAsync_WhenTheSellerDidNotDecideInTime_FreesTheBottlesAndTellsTheSeller(AuctionDealStatus status)
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id, quantity: 3, reservedQuantity: 2);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 2)], title: "The lot", status: AuctionStatus.Sold);
        var deal = SeedDeal(db, auction.Id, buyer.Id, 150m, status, cancelledByBuyer: status == AuctionDealStatus.Cancelled,
            sellerDecisionDueAt: Now);
        var notifications = new Mock<INotificationService>();

        var expired = await CreateCloser(db, notificationService: notifications.Object).ExpireDecisionsAsync(CancellationToken.None);

        Assert.Equal(1, expired);
        await using var check = OtherContext(db);
        Assert.Equal(Now, (await check.AuctionDeals.SingleAsync(d => d.Id == deal.Id)).SellerDecidedAt);
        var freed = await check.Bottles.SingleAsync();
        Assert.Equal((3, 0), (freed.Quantity, freed.ReservedQuantity));
        notifications.Verify(n => n.CreateSystemAsync(seller.Id, NotificationType.AuctionEnded, auction.Id, "The lot",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExpireDecisionsAsync_LeavesDecisionsNotDueDecidedOrNotTheSellersAlone()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, quantity: 4, reservedQuantity: 4);
        var notDue = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold);
        var decided = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold);
        var sellerCancelled = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold);
        var awaitingReceipt = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold);
        var buyer = SeedUser(db, "Buyer");
        SeedDeal(db, notDue.Id, buyer.Id, 100m, AuctionDealStatus.Declined, sellerDecisionDueAt: Now.AddMinutes(1));
        SeedDeal(db, decided.Id, buyer.Id, 100m, AuctionDealStatus.Expired, sellerDecisionDueAt: Now.AddHours(-1), sellerDecidedAt: Now.AddHours(-2));
        SeedDeal(db, sellerCancelled.Id, buyer.Id, 100m, AuctionDealStatus.Cancelled, sellerDecisionDueAt: Now.AddHours(-1));
        SeedDeal(db, awaitingReceipt.Id, buyer.Id, 100m, AuctionDealStatus.AwaitingReceipt, sellerDecisionDueAt: Now.AddHours(-1));
        var notifications = new Mock<INotificationService>();

        var expired = await CreateCloser(db, notificationService: notifications.Object).ExpireDecisionsAsync(CancellationToken.None);

        Assert.Equal(0, expired);
        await using var check = OtherContext(db);
        Assert.Equal(4, (await check.Bottles.SingleAsync()).ReservedQuantity);
        Assert.Empty(notifications.Invocations);
    }

    [Fact]
    public async Task ExpireDecisionsAsync_WhenAnOfferExpiresNow_LeavesItsSellerTheFullDecisionTime()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id, quantity: 1, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold);
        SeedDeal(db, auction.Id, bidder.Id, 90m, AuctionDealStatus.Offered, answerDueAt: Now.AddMinutes(-1));

        var expired = await CreateCloser(db).ExpireDecisionsAsync(CancellationToken.None);

        Assert.Equal(1, expired);
        await using var check = OtherContext(db);
        Assert.Null((await check.AuctionDeals.SingleAsync()).SellerDecidedAt);
        Assert.Equal(1, (await check.Bottles.SingleAsync()).ReservedQuantity);
    }

    [Fact]
    public async Task ExpireDecisionsAsync_WhenTheBidderAcceptsAsTheOfferExpires_LeavesTheAcceptAndSendsNothing()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var auction = SeedAuction(db, seller.Id, [], status: AuctionStatus.Sold);
        var deal = SeedDeal(db, auction.Id, bidder.Id, 90m, AuctionDealStatus.Offered, answerDueAt: Now);
        var notifications = new Mock<INotificationService>();
        await using var racing = OtherContext(db, new BeforeCommandInterceptor("UPDATE \"AuctionDeals\"", async connection =>
        {
            await using var other = ContextOn(connection);
            await other.AuctionDeals.ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, AuctionDealStatus.AwaitingReceipt));
        }));

        var expired = await CreateCloser(racing, notificationService: notifications.Object).ExpireDecisionsAsync(CancellationToken.None);

        Assert.Equal(0, expired);
        await using var check = OtherContext(db);
        Assert.Equal(AuctionDealStatus.AwaitingReceipt, (await check.AuctionDeals.SingleAsync(d => d.Id == deal.Id)).Status);
        Assert.Empty(notifications.Invocations);
    }

    [Fact]
    public async Task ExpireDecisionsAsync_WhenTheSellerDecidesAsTheDecisionExpires_KeepsTheBottlesReservedAndSendsNothing()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id, quantity: 1, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold);
        SeedDeal(db, auction.Id, buyer.Id, 150m, AuctionDealStatus.Declined, sellerDecisionDueAt: Now);
        var notifications = new Mock<INotificationService>();
        await using var racing = OtherContext(db, new BeforeTransactionInterceptor(async connection =>
        {
            await using var other = ContextOn(connection);
            await other.AuctionDeals.ExecuteUpdateAsync(s => s.SetProperty(d => d.SellerDecidedAt, Now));
        }));

        var expired = await CreateCloser(racing, notificationService: notifications.Object).ExpireDecisionsAsync(CancellationToken.None);

        Assert.Equal(0, expired);
        await using var check = OtherContext(db);
        Assert.Equal(1, (await check.Bottles.SingleAsync()).ReservedQuantity);
        Assert.Empty(notifications.Invocations);
    }

    [Fact]
    public async Task ExpireDecisionsAsync_WhenOneDealFails_LogsItAndExpiresTheOthers()
    {
        var logger = new ListLogger<AuctionCloser>();
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id, quantity: 1, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold);
        var deal = SeedDeal(db, auction.Id, buyer.Id, 150m, AuctionDealStatus.Declined, sellerDecisionDueAt: Now);
        await using var throwing = OtherContext(db, new BeforeCommandInterceptor(
            "UPDATE \"Bottles\"", _ => throw new InvalidOperationException("The database is gone.")));

        var expired = await CreateCloser(throwing, logger: logger).ExpireDecisionsAsync(CancellationToken.None);

        Assert.Equal(0, expired);
        await using var check = OtherContext(db);
        Assert.Null((await check.AuctionDeals.SingleAsync()).SellerDecidedAt);
        Assert.Contains(deal.Id.ToString(), Assert.Single(logger.Entries).Message);
    }
}
