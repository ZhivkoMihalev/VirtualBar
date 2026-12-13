using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using VirtualBar.Application.Common;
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
/// <see cref="AuctionDealService"/> (#215) on SQLite, without its decorator: from the closed auction to the bottles in the
/// buyer's bar, and how each conditional update decides a race the guards could not see.
/// </summary>
public sealed class AuctionDealServiceTests
{
    private static AuctionDealService CreateService(
        AppDbContext db,
        Guid userId,
        MutableTimeProvider? clock = null,
        INotificationService? notificationService = null,
        IBadgeService? badgeService = null) =>
        new(
            db,
            CurrentUser(userId),
            notificationService ?? Mock.Of<INotificationService>(),
            badgeService ?? Mock.Of<IBadgeService>(),
            Mock.Of<IWebHostEnvironment>(),
            NullLogger<AuctionDealService>.Instance,
            Options.Create(new AuctionOptions()),
            Options.Create(new DealRatingOptions()),
            clock ?? Clock());

    private static DateTime Now => Start.UtcDateTime;

    /// <summary>A sold auction of <paramref name="items"/> and its winner's deal, awaiting receipt at 150.</summary>
    private static (Auction Auction, AuctionDeal Deal) SeedSold(
        AppDbContext db, AppUser seller, AppUser buyer, params (Guid BottleId, int Quantity)[] items)
    {
        var auction = SeedAuction(db, seller.Id, items, title: "The lot", currentPrice: 150m, leadingBidderId: buyer.Id,
            bidsCount: 1, endsAt: Now.AddDays(-1), status: AuctionStatus.Sold);
        SeedBid(db, auction.Id, buyer.Id, 150m);
        var deal = SeedDeal(db, auction.Id, buyer.Id, 150m, AuctionDealStatus.AwaitingReceipt, createdAt: Now.AddDays(-1));
        return (auction, deal);
    }

    private static async Task<AuctionDeal> StoredDealAsync(AppDbContext db, Guid dealId)
    {
        await using var check = OtherContext(db);
        return await check.AuctionDeals.SingleAsync(d => d.Id == dealId);
    }

    private static async Task<List<Bottle>> BottlesOfAsync(AppDbContext db, Guid userId)
    {
        await using var check = OtherContext(db);
        return await check.Bottles.Where(b => b.UserId == userId).OrderBy(b => b.CreatedAt).ToListAsync();
    }

    // ---------- ConfirmReceiptAsync ----------

    [Fact]
    public async Task ConfirmReceiptAsync_WhenALotOfTwoEntriesArrives_MovesThemAsTwoHiddenEntriesAndAsksTheBuyer()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var two = SeedBottle(db, seller.Id, name: "Ardbeg 10", quantity: 2, reservedQuantity: 2);
        var one = SeedBottle(db, seller.Id, name: "Talisker 18", quantity: 1, reservedQuantity: 1);
        SeedImage(db, two.Id, "https://img.example/ardbeg.jpg");
        var (auction, deal) = SeedSold(db, seller, buyer, (two.Id, 2), (one.Id, 1));
        var notifications = new Mock<INotificationService>();
        var badges = new Mock<IBadgeService>();

        var result = await CreateService(db, buyer.Id, notificationService: notifications.Object, badgeService: badges.Object)
            .ConfirmReceiptAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(AuctionDealStatus.Completed, result.Data!.Deal!.Status);
        var stored = await StoredDealAsync(db, deal.Id);
        Assert.Equal((AuctionDealStatus.Completed, Now, OfferBarChoice.Pending), (stored.Status, stored.CompletedAt, stored.BarChoice));
        Assert.All(await BottlesOfAsync(db, seller.Id), b => Assert.True(b.IsDeleted));
        var copies = await BottlesOfAsync(db, buyer.Id);
        Assert.Equal([("Ardbeg 10", 2, Now), ("Talisker 18", 1, Now.AddTicks(1))], copies.Select(b => (b.Name, b.Quantity, b.CreatedAt)));
        Assert.All(copies, b =>
        {
            Assert.True(b.IsDeleted);
            Assert.Equal(deal.Id, b.AcquiredFromAuctionDealId);
            Assert.Equal(0, b.ReservedQuantity);
        });
        await using var check = OtherContext(db);
        Assert.Equal("https://img.example/ardbeg.jpg", (await check.BottleImages.SingleAsync(i => i.BottleId == copies[0].Id)).Url);
        notifications.Verify(n => n.CreateAsync(seller.Id, NotificationType.AuctionSaleCompleted, auction.Id, "The lot", It.IsAny<CancellationToken>()), Times.Once);
        notifications.Verify(n => n.CreateSystemAsync(buyer.Id, NotificationType.AuctionAddToBarOffered, auction.Id, "The lot", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(2, notifications.Invocations.Count);
        badges.Verify(b => b.EvaluateAsync(seller.Id, BadgeTrigger.OfferAccepted, It.IsAny<CancellationToken>()), Times.Once);
        badges.Verify(b => b.EvaluateAsync(buyer.Id, BadgeTrigger.OfferAccepted, It.IsAny<CancellationToken>()), Times.Once);
        badges.Verify(b => b.EvaluateAsync(seller.Id, BadgeTrigger.AuctionSold, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(3, badges.Invocations.Count);
    }

    [Fact]
    public async Task ConfirmReceiptAsync_WhenTheLotHeldPartOfAnEntry_LeavesTheRestInTheSellersBar()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var entry = SeedBottle(db, seller.Id, quantity: 3, reservedQuantity: 2);
        var (_, deal) = SeedSold(db, seller, buyer, (entry.Id, 2));

        var result = await CreateService(db, buyer.Id).ConfirmReceiptAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        var kept = Assert.Single(await BottlesOfAsync(db, seller.Id));
        Assert.Equal((1, 0, false), (kept.Quantity, kept.ReservedQuantity, kept.IsDeleted));
        Assert.Equal(2, Assert.Single(await BottlesOfAsync(db, buyer.Id)).Quantity);
    }

    [Fact]
    public async Task ConfirmReceiptAsync_WhenTheDealNoLongerAwaitsReceipt_ChangesNothing()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var (_, deal) = SeedSold(db, seller, buyer, (bottle.Id, 1));
        await db.AuctionDeals.ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, AuctionDealStatus.Cancelled));
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, buyer.Id, notificationService: notifications.Object).ConfirmReceiptAsync(deal.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(AuctionDealService.NotAwaitingReceiptMessage, result.Error);
        Assert.Empty(await BottlesOfAsync(db, buyer.Id));
        Assert.Empty(notifications.Invocations);
    }

    [Fact]
    public async Task ConfirmReceiptAsync_WhenABottleOfTheLotIsNoLongerReserved_RollsTheWholeLotBack()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var first = SeedBottle(db, seller.Id, name: "First", reservedQuantity: 1);
        var second = SeedBottle(db, seller.Id, name: "Second", reservedQuantity: 1);
        var (_, deal) = SeedSold(db, seller, buyer, (first.Id, 1), (second.Id, 1));

        // The entry the confirm moves last has lost its reservation; the one it moved before must come back.
        var lastMoved = await db.AuctionItems.OrderBy(i => i.BottleId).Select(i => i.BottleId).LastAsync();
        await db.Bottles.Where(b => b.Id == lastMoved).ExecuteUpdateAsync(s => s.SetProperty(b => b.ReservedQuantity, 0));

        var result = await CreateService(db, buyer.Id).ConfirmReceiptAsync(deal.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(AuctionDealService.LotGoneMessage, result.Error);
        Assert.Equal(AuctionDealStatus.AwaitingReceipt, (await StoredDealAsync(db, deal.Id)).Status);
        Assert.All(await BottlesOfAsync(db, seller.Id), b => Assert.False(b.IsDeleted));
        Assert.Empty(await BottlesOfAsync(db, buyer.Id));
    }

    // ---------- CancelAsync ----------

    [Fact]
    public async Task CancelAsync_WhenTheSellerCancels_EndsTheLotFreesTheBottlesAndTellsTheBuyer()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id, quantity: 3, reservedQuantity: 2);
        var (auction, deal) = SeedSold(db, seller, buyer, (bottle.Id, 2));
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, seller.Id, notificationService: notifications.Object).CancelAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        var stored = await StoredDealAsync(db, deal.Id);
        Assert.Equal((AuctionDealStatus.Cancelled, Now, false), (stored.Status, stored.CancelledAt, stored.CancelledByBuyer));
        Assert.Null(stored.SellerDecisionDueAt);
        var freed = Assert.Single(await BottlesOfAsync(db, seller.Id));
        Assert.Equal((3, 0), (freed.Quantity, freed.ReservedQuantity));
        notifications.Verify(n => n.CreateAsync(buyer.Id, NotificationType.AuctionDealCancelled, auction.Id, "The lot", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Single(notifications.Invocations);
        Assert.Null(result.Data!.PendingSellerDecision);
    }

    [Fact]
    public async Task CancelAsync_WhenTheBuyerBacksOut_KeepsTheBottlesReservedAndAsksTheSellerToDecide()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id, quantity: 1, reservedQuantity: 1);
        var (auction, deal) = SeedSold(db, seller, buyer, (bottle.Id, 1));
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, buyer.Id, notificationService: notifications.Object).CancelAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        var stored = await StoredDealAsync(db, deal.Id);
        Assert.Equal((AuctionDealStatus.Cancelled, true, Now.AddHours(48)), (stored.Status, stored.CancelledByBuyer, stored.SellerDecisionDueAt));
        Assert.Equal(1, Assert.Single(await BottlesOfAsync(db, seller.Id)).ReservedQuantity);
        notifications.Verify(n => n.CreateAsync(seller.Id, NotificationType.AuctionBuyerBackedOut, auction.Id, "The lot", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Single(notifications.Invocations);
    }

    [Fact]
    public async Task CancelAsync_WhenTheDealNoLongerAwaitsReceipt_ChangesNothing()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var (_, deal) = SeedSold(db, seller, buyer, (bottle.Id, 1));
        await db.AuctionDeals.ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, AuctionDealStatus.Completed));

        var result = await CreateService(db, seller.Id).CancelAsync(deal.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(1, Assert.Single(await BottlesOfAsync(db, seller.Id)).ReservedQuantity);
    }

    // ---------- OfferNextAsync and ReleaseAsync ----------

    /// <summary>A lot whose winner backed out, with two more bidders: 180 (who bid 150 first) and 170.</summary>
    private static (AppUser Seller, Bottle Bottle, Auction Auction, AuctionDeal Backed, AppUser Second, AppUser Third) SeedBackedOut(AppDbContext db)
    {
        var seller = SeedUser(db, "Seller");
        var winner = SeedUser(db, "Winner");
        var second = SeedUser(db, "Second");
        var third = SeedUser(db, "Third");
        var bottle = SeedBottle(db, seller.Id, quantity: 2, reservedQuantity: 2);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 2)], title: "The lot", currentPrice: 200m,
            leadingBidderId: winner.Id, bidsCount: 4, endsAt: Now.AddDays(-1), status: AuctionStatus.Sold);
        SeedBid(db, auction.Id, second.Id, 150m);
        SeedBid(db, auction.Id, third.Id, 170m);
        SeedBid(db, auction.Id, second.Id, 180m);
        SeedBid(db, auction.Id, winner.Id, 200m);
        var backed = SeedDeal(db, auction.Id, winner.Id, 200m, AuctionDealStatus.Cancelled, createdAt: Now.AddDays(-1),
            cancelledByBuyer: true, sellerDecisionDueAt: Now.AddHours(40), cancelledAt: Now.AddHours(-8));
        return (seller, bottle, auction, backed, second, third);
    }

    [Fact]
    public async Task OfferNextAsync_WhenTheWinnerBackedOut_OffersTheLotToTheNextBidderAtTheirHighestBid()
    {
        await using var db = CreateSqliteDbContext();
        var (seller, _, auction, backed, second, _) = SeedBackedOut(db);
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, seller.Id, notificationService: notifications.Object).OfferNextAsync(auction.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(Now, (await StoredDealAsync(db, backed.Id)).SellerDecidedAt);
        await using var check = OtherContext(db);
        var offered = await check.AuctionDeals.SingleAsync(d => d.BuyerId == second.Id);
        Assert.Equal((AuctionDealStatus.Offered, 180m), (offered.Status, offered.Price));
        Assert.Equal((Now, Now.AddHours(48), Now), (offered.OfferedAt, offered.AnswerDueAt, offered.CreatedAt));
        Assert.Null(offered.SellerDecidedAt);
        notifications.Verify(n => n.CreateAsync(second.Id, NotificationType.AuctionLotOffered, auction.Id, "The lot", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(AuctionDealStatus.Offered, result.Data!.Deal!.Status);
        Assert.Null(result.Data.PendingSellerDecision);
    }

    [Fact]
    public async Task OfferNextAsync_WhenNoBidderIsLeft_ChangesNothing()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var (auction, deal) = SeedSold(db, seller, buyer, (bottle.Id, 1));
        await db.AuctionDeals.ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Status, AuctionDealStatus.Cancelled)
            .SetProperty(d => d.CancelledByBuyer, true)
            .SetProperty(d => d.SellerDecisionDueAt, Now.AddHours(1)));

        var result = await CreateService(db, seller.Id).OfferNextAsync(auction.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(AuctionDealService.NoNextBidderMessage, result.Error);
        Assert.Null((await StoredDealAsync(db, deal.Id)).SellerDecidedAt);
    }

    [Fact]
    public async Task OfferNextAsync_WhenTheDecisionWasMadeMeanwhile_MakesNoSecondOffer()
    {
        await using var db = CreateSqliteDbContext();
        var (seller, _, auction, _, _, _) = SeedBackedOut(db);
        await db.AuctionDeals.ExecuteUpdateAsync(s => s.SetProperty(d => d.SellerDecidedAt, Now.AddMinutes(-1)));
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, seller.Id, notificationService: notifications.Object).OfferNextAsync(auction.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(AuctionDealService.NoDecisionPendingMessage, result.Error);
        await using var check = OtherContext(db);
        Assert.Equal(1, await check.AuctionDeals.CountAsync());
        Assert.Empty(notifications.Invocations);
    }

    [Fact]
    public async Task ReleaseAsync_WhenADecisionIsPending_FreesTheBottles()
    {
        await using var db = CreateSqliteDbContext();
        var (seller, bottle, auction, backed, _, _) = SeedBackedOut(db);
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, seller.Id, notificationService: notifications.Object).ReleaseAsync(auction.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(Now, (await StoredDealAsync(db, backed.Id)).SellerDecidedAt);
        await using var check = OtherContext(db);
        Assert.Equal(0, (await check.Bottles.SingleAsync(b => b.Id == bottle.Id)).ReservedQuantity);
        Assert.Empty(notifications.Invocations);
        Assert.Null(result.Data!.PendingSellerDecision);
    }

    [Fact]
    public async Task ReleaseAsync_WhenNoDecisionIsPending_KeepsTheBottlesReserved()
    {
        await using var db = CreateSqliteDbContext();
        var (seller, bottle, auction, _, _, _) = SeedBackedOut(db);
        await db.AuctionDeals.ExecuteUpdateAsync(s => s.SetProperty(d => d.SellerDecidedAt, Now.AddMinutes(-1)));

        var result = await CreateService(db, seller.Id).ReleaseAsync(auction.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(AuctionDealService.NoDecisionPendingMessage, result.Error);
        await using var check = OtherContext(db);
        Assert.Equal(2, (await check.Bottles.SingleAsync(b => b.Id == bottle.Id)).ReservedQuantity);
    }

    // ---------- AcceptOfferAsync and DeclineOfferAsync ----------

    private static (AppUser Seller, Auction Auction, AuctionDeal Offered) SeedOffered(AppDbContext db, DateTime answerDueAt)
    {
        var (seller, _, auction, _, second, _) = SeedBackedOut(db);
        db.AuctionDeals.ExecuteUpdate(s => s.SetProperty(d => d.SellerDecidedAt, Now.AddHours(-1)));
        var offered = SeedDeal(db, auction.Id, second.Id, 180m, AuctionDealStatus.Offered, createdAt: Now.AddHours(-1), answerDueAt: answerDueAt);
        return (seller, auction, offered);
    }

    [Fact]
    public async Task AcceptOfferAsync_WhenTheOfferIsOpen_AwaitsReceiptAndTellsTheSeller()
    {
        await using var db = CreateSqliteDbContext();
        var (seller, auction, offered) = SeedOffered(db, Now.AddSeconds(1));
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, offered.BuyerId, notificationService: notifications.Object).AcceptOfferAsync(offered.Id, CancellationToken.None);

        Assert.True(result.Success);
        var stored = await StoredDealAsync(db, offered.Id);
        Assert.Equal((AuctionDealStatus.AwaitingReceipt, Now), (stored.Status, stored.AcceptedAt));
        notifications.Verify(n => n.CreateAsync(seller.Id, NotificationType.AuctionLotOfferAnswered, auction.Id, "The lot", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(AuctionDealStatus.AwaitingReceipt, result.Data!.Deal!.Status);
    }

    [Fact]
    public async Task AcceptOfferAsync_WhenTheAnswerTimeIsUp_ChangesNothing()
    {
        await using var db = CreateSqliteDbContext();
        var (_, _, offered) = SeedOffered(db, Now);
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, offered.BuyerId, notificationService: notifications.Object).AcceptOfferAsync(offered.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(AuctionDealService.NotOfferedMessage, result.Error);
        Assert.Equal(AuctionDealStatus.Offered, (await StoredDealAsync(db, offered.Id)).Status);
        Assert.Empty(notifications.Invocations);
    }

    [Fact]
    public async Task DeclineOfferAsync_WhenOffered_DeclinesAndGivesTheSellerTheirDecisionTime()
    {
        await using var db = CreateSqliteDbContext();
        var (seller, auction, offered) = SeedOffered(db, Now.AddHours(10));
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, offered.BuyerId, notificationService: notifications.Object).DeclineOfferAsync(offered.Id, CancellationToken.None);

        Assert.True(result.Success);
        var stored = await StoredDealAsync(db, offered.Id);
        Assert.Equal((AuctionDealStatus.Declined, Now.AddHours(48)), (stored.Status, stored.SellerDecisionDueAt));
        notifications.Verify(n => n.CreateAsync(seller.Id, NotificationType.AuctionLotOfferAnswered, auction.Id, "The lot", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeclineOfferAsync_WhenNoLongerOffered_ChangesNothing()
    {
        await using var db = CreateSqliteDbContext();
        var (_, _, offered) = SeedOffered(db, Now.AddHours(10));
        await db.AuctionDeals.Where(d => d.Id == offered.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, AuctionDealStatus.AwaitingReceipt));

        var result = await CreateService(db, offered.BuyerId).DeclineOfferAsync(offered.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(AuctionDealStatus.AwaitingReceipt, (await StoredDealAsync(db, offered.Id)).Status);
    }

    // ---------- AddToBarAsync and SkipAddToBarAsync ----------

    /// <summary>A lot of two entries (2 + 1) that the buyer confirmed: both copies wait hidden.</summary>
    private static async Task<(AppUser Seller, AppUser Buyer, Auction Auction, AuctionDeal Deal)> SeedConfirmedAsync(AppDbContext db)
    {
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var two = SeedBottle(db, seller.Id, name: "Ardbeg 10", quantity: 2, reservedQuantity: 2);
        var one = SeedBottle(db, seller.Id, name: "Talisker 18", quantity: 1, reservedQuantity: 1);
        var (auction, deal) = SeedSold(db, seller, buyer, (two.Id, 2), (one.Id, 1));
        await CreateService(db, buyer.Id).ConfirmReceiptAsync(deal.Id, CancellationToken.None);
        return (seller, buyer, auction, deal);
    }

    [Fact]
    public async Task AddToBarAsync_WhenTheBuyerAdds_RestoresEveryCopyAndTellsTheFollowersOnce()
    {
        await using var db = CreateSqliteDbContext();
        var (_, buyer, auction, deal) = await SeedConfirmedAsync(db);
        var follower = SeedUser(db, "Follower");
        SeedFollow(db, follower.Id, buyer.Id);
        var clock = Clock();
        clock.Advance(TimeSpan.FromDays(1));
        var notifications = new Mock<INotificationService>();
        var badges = new Mock<IBadgeService>();

        var result = await CreateService(db, buyer.Id, clock, notifications.Object, badges.Object).AddToBarAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(OfferBarChoice.Added, (await StoredDealAsync(db, deal.Id)).BarChoice);
        var bottles = await BottlesOfAsync(db, buyer.Id);
        Assert.Equal(2, bottles.Count);
        Assert.All(bottles, b => Assert.Equal((false, Now.AddDays(1)), (b.IsDeleted, b.CreatedAt)));
        Assert.Equal(3, bottles.Sum(b => b.Quantity));
        var first = bottles.Single(b => b.Name == "Ardbeg 10");
        notifications.Verify(n => n.CreateBulkAsync(It.Is<IEnumerable<Guid>>(ids => Same(ids, follower.Id)),
            NotificationType.NewBottleFromFollowing, first.Id, "Ardbeg 10", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Single(notifications.Invocations);
        badges.Verify(b => b.EvaluateAsync(buyer.Id, BadgeTrigger.BottleAdded, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(OfferBarChoice.Added, result.Data!.Deal!.BarChoice);
        Assert.Equal(auction.Id, result.Data.Id);
    }

    [Fact]
    public async Task AddToBarAsync_WhenTheBuyerHasTheSameBottle_JoinsThatEntryAndRestoresTheOthers()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var product = SeedProduct(db, "Lagavulin 16");
        var own = SeedBottle(db, buyer.Id, productId: product.Id, vintageYear: 2010, quantity: 1);
        var matching = SeedBottle(db, seller.Id, productId: product.Id, vintageYear: 2010, quantity: 2, reservedQuantity: 2);
        var opened = SeedBottle(db, seller.Id, productId: product.Id, vintageYear: 2010, condition: BottleCondition.Opened, reservedQuantity: 1);
        var otherVintage = SeedBottle(db, seller.Id, productId: product.Id, vintageYear: 2012, reservedQuantity: 1);
        var unlinked = SeedBottle(db, seller.Id, name: "Lagavulin 16", vintageYear: 2010, reservedQuantity: 1);
        var (_, deal) = SeedSold(db, seller, buyer, (matching.Id, 2), (opened.Id, 1), (otherVintage.Id, 1), (unlinked.Id, 1));
        await CreateService(db, buyer.Id).ConfirmReceiptAsync(deal.Id, CancellationToken.None);
        var follower = SeedUser(db, "Follower");
        SeedFollow(db, follower.Id, buyer.Id);
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, buyer.Id, notificationService: notifications.Object).AddToBarAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        var live = (await BottlesOfAsync(db, buyer.Id)).Where(b => !b.IsDeleted).ToList();
        Assert.Equal(4, live.Count);
        Assert.Equal(3, live.Single(b => b.Id == own.Id).Quantity);
        Assert.Single(live, b => b.Condition == BottleCondition.Opened);
        Assert.Single(live, b => b.VintageYear == 2012);
        Assert.Single(live, b => b.ProductId is null);
        notifications.Verify(n => n.CreateBulkAsync(It.IsAny<IEnumerable<Guid>>(), NotificationType.NewBottleFromFollowing,
            own.Id, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AddToBarAsync_AfterSkipping_AddsTheLot()
    {
        await using var db = CreateSqliteDbContext();
        var (_, buyer, _, deal) = await SeedConfirmedAsync(db);
        var service = CreateService(db, buyer.Id);
        await service.SkipAddToBarAsync(deal.Id, CancellationToken.None);

        var result = await service.AddToBarAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(OfferBarChoice.Added, (await StoredDealAsync(db, deal.Id)).BarChoice);
        Assert.All(await BottlesOfAsync(db, buyer.Id), b => Assert.False(b.IsDeleted));
    }

    [Fact]
    public async Task AddToBarAsync_WhenAddedAlready_ChangesNothing()
    {
        await using var db = CreateSqliteDbContext();
        var (_, buyer, _, deal) = await SeedConfirmedAsync(db);
        var service = CreateService(db, buyer.Id);
        await service.AddToBarAsync(deal.Id, CancellationToken.None);
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, buyer.Id, notificationService: notifications.Object).AddToBarAsync(deal.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(AuctionDealService.NotAwaitingBarChoiceMessage, result.Error);
        Assert.Equal(2, (await BottlesOfAsync(db, buyer.Id)).Count);
        Assert.Empty(notifications.Invocations);
    }

    [Fact]
    public async Task AddToBarAsync_WhenTheDealIsNotCompleted_ChangesNothing()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var (_, deal) = SeedSold(db, seller, buyer, (bottle.Id, 1));

        var result = await CreateService(db, buyer.Id).AddToBarAsync(deal.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(OfferBarChoice.Added, (await StoredDealAsync(db, deal.Id)).BarChoice);
        Assert.Equal(AuctionDealStatus.AwaitingReceipt, (await StoredDealAsync(db, deal.Id)).Status);
    }

    [Fact]
    public async Task AddToBarAsync_WhenTheBoughtBottlesAreGone_RollsTheChoiceBack()
    {
        await using var db = CreateSqliteDbContext();
        var (_, buyer, _, deal) = await SeedConfirmedAsync(db);
        await db.Bottles.Where(b => b.AcquiredFromAuctionDealId == deal.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.AcquiredFromAuctionDealId, (Guid?)null));

        var result = await CreateService(db, buyer.Id).AddToBarAsync(deal.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(AuctionDealService.BoughtGoneMessage, result.Error);
        Assert.Equal(OfferBarChoice.Pending, (await StoredDealAsync(db, deal.Id)).BarChoice);
    }

    [Fact]
    public async Task SkipAddToBarAsync_WhenPending_SkipsAndLeavesTheCopiesHidden()
    {
        await using var db = CreateSqliteDbContext();
        var (_, buyer, auction, deal) = await SeedConfirmedAsync(db);
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, buyer.Id, notificationService: notifications.Object).SkipAddToBarAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(auction.Id, result.Data!.Id);
        Assert.Equal(OfferBarChoice.Skipped, (await StoredDealAsync(db, deal.Id)).BarChoice);
        Assert.All(await BottlesOfAsync(db, buyer.Id), b => Assert.True(b.IsDeleted));
        Assert.Empty(notifications.Invocations);
    }

    [Fact]
    public async Task SkipAddToBarAsync_AfterAdding_ChangesNothing()
    {
        await using var db = CreateSqliteDbContext();
        var (_, buyer, _, deal) = await SeedConfirmedAsync(db);
        var service = CreateService(db, buyer.Id);
        await service.AddToBarAsync(deal.Id, CancellationToken.None);

        var result = await service.SkipAddToBarAsync(deal.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(OfferBarChoice.Added, (await StoredDealAsync(db, deal.Id)).BarChoice);
    }

    // ---------- The whole chain ----------

    [Fact]
    public async Task TheChain_WinnerBacksOutNextDeclinesThirdAcceptsConfirmsAndAdds_PutsTheLotInTheThirdBiddersBar()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var winner = SeedUser(db, "Winner");
        var second = SeedUser(db, "Second");
        var third = SeedUser(db, "Third");
        var bottle = SeedBottle(db, seller.Id, name: "Port Ellen 1979", quantity: 3, reservedQuantity: 2);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 2)], currentPrice: 300m, leadingBidderId: winner.Id,
            bidsCount: 3, endsAt: Now.AddMinutes(-1));
        SeedBid(db, auction.Id, third.Id, 200m);
        SeedBid(db, auction.Id, second.Id, 250m);
        SeedBid(db, auction.Id, winner.Id, 300m);
        var clock = Clock();

        Assert.Equal(1, await new AuctionCloser(db, Mock.Of<INotificationService>(), Options.Create(new AuctionOptions()), clock,
            NullLogger<AuctionCloser>.Instance).CloseEndedAsync(CancellationToken.None));
        var winnersDeal = await db.AuctionDeals.AsNoTracking().SingleAsync();

        clock.Advance(TimeSpan.FromHours(1));
        Assert.True((await CreateService(db, winner.Id, clock).CancelAsync(winnersDeal.Id, CancellationToken.None)).Success);

        clock.Advance(TimeSpan.FromHours(1));
        var offeredToSecond = await CreateService(db, seller.Id, clock).OfferNextAsync(auction.Id, CancellationToken.None);
        Assert.Equal((second.Id, 250m), (offeredToSecond.Data!.Deal!.BuyerId, offeredToSecond.Data.Deal.Price));

        clock.Advance(TimeSpan.FromHours(1));
        Assert.True((await CreateService(db, second.Id, clock).DeclineOfferAsync(offeredToSecond.Data.Deal.Id, CancellationToken.None)).Success);

        clock.Advance(TimeSpan.FromHours(1));
        var offeredToThird = await CreateService(db, seller.Id, clock).OfferNextAsync(auction.Id, CancellationToken.None);
        Assert.Equal((third.Id, 200m), (offeredToThird.Data!.Deal!.BuyerId, offeredToThird.Data.Deal.Price));
        var thirdsDealId = offeredToThird.Data.Deal.Id;

        clock.Advance(TimeSpan.FromHours(1));
        var thirdsService = CreateService(db, third.Id, clock);
        Assert.True((await thirdsService.AcceptOfferAsync(thirdsDealId, CancellationToken.None)).Success);
        clock.Advance(TimeSpan.FromDays(3));
        Assert.True((await thirdsService.ConfirmReceiptAsync(thirdsDealId, CancellationToken.None)).Success);
        var added = await thirdsService.AddToBarAsync(thirdsDealId, CancellationToken.None);

        Assert.True(added.Success);
        var kept = Assert.Single(await BottlesOfAsync(db, seller.Id));
        Assert.Equal((1, 0, false), (kept.Quantity, kept.ReservedQuantity, kept.IsDeleted));
        var bought = Assert.Single(await BottlesOfAsync(db, third.Id));
        Assert.Equal(("Port Ellen 1979", 2, false), (bought.Name, bought.Quantity, bought.IsDeleted));
        Assert.Empty(await BottlesOfAsync(db, winner.Id));
        Assert.Empty(await BottlesOfAsync(db, second.Id));
        await using var check = OtherContext(db);
        Assert.Equal(
            [(winner.Id, AuctionDealStatus.Cancelled), (second.Id, AuctionDealStatus.Declined), (third.Id, AuctionDealStatus.Completed)],
            (await check.AuctionDeals.OrderBy(d => d.CreatedAt).ToListAsync()).Select(d => (d.BuyerId, d.Status)));
    }
}
