using System.Data.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Auctions;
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
/// <see cref="AuctionService"/> (#215) on SQLite, without its decorator: what the service does once the guards passed,
/// and how its conditional updates decide a race the guards could not see.
/// </summary>
public sealed class AuctionServiceTests
{
    private static AuctionService CreateService(
        AppDbContext db,
        Guid? userId,
        MutableTimeProvider? clock = null,
        INotificationService? notificationService = null,
        bool isAdmin = false,
        AuctionOptions? options = null) =>
        new(
            db,
            CurrentUser(userId, isAdmin),
            notificationService ?? Mock.Of<INotificationService>(),
            Options.Create(options ?? new AuctionOptions()),
            Options.Create(new DealRatingOptions()),
            clock ?? Clock());

    private static StartAuctionRequest StartRequest(params (Guid BottleId, int Quantity)[] items) => new()
    {
        Title = items.Length > 1 ? "The lot" : null,
        Currency = "eur",
        StartingPrice = 100m,
        Items = items.Select(i => new AuctionItemRequest { BottleId = i.BottleId, Quantity = i.Quantity }).ToList(),
        AcceptLegalNotice = true,
    };

    private static DateTime Now => Start.UtcDateTime;

    // ---------- StartAsync ----------

    [Fact]
    public async Task StartAsync_WhenTheLotIsValid_ReservesTheBottlesAndStartsTheAuction()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, quantity: 3);

        var result = await CreateService(db, seller.Id).StartAsync(StartRequest((bottle.Id, 2)), CancellationToken.None);

        Assert.True(result.Success);
        var auction = await db.Auctions.Include(a => a.Items).SingleAsync();
        Assert.Equal(AuctionStatus.Active, auction.Status);
        Assert.Equal(seller.Id, auction.SellerId);
        Assert.Equal("EUR", auction.Currency);
        Assert.Equal(Now, auction.StartsAt);
        Assert.Equal(Now.AddDays(7), auction.EndsAt);
        Assert.Equal(Now, auction.TermsAcceptedAt);
        var item = Assert.Single(auction.Items);
        Assert.Equal((bottle.Id, 2, 0), (item.BottleId, item.Quantity, item.Position));
        Assert.Equal(2, (await OtherContext(db).Bottles.SingleAsync()).ReservedQuantity);
        Assert.Equal(auction.Id, result.Data!.Id);
    }

    [Fact]
    public async Task StartAsync_WhenADurationIsGiven_EndsThatManyDaysLater()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var request = StartRequest((bottle.Id, 1));
        request.DurationDays = 3;

        await CreateService(db, seller.Id).StartAsync(request, CancellationToken.None);

        Assert.Equal(Now.AddDays(3), (await db.Auctions.SingleAsync()).EndsAt);
    }

    [Fact]
    public async Task StartAsync_WhenTheTitleIsBlankForOneEntry_TakesTheBottlesName()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, name: "  Port Ellen 1979  ", quantity: 2);
        var request = StartRequest((bottle.Id, 2));
        request.Title = "   ";

        var result = await CreateService(db, seller.Id).StartAsync(request, CancellationToken.None);

        Assert.Equal("Port Ellen 1979", result.Data!.Title);
    }

    [Fact]
    public async Task StartAsync_WhenTheBottlesNameIsLongerThanATitle_CutsItToTheLimit()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, name: new string('x', AuctionLimits.MaxTitleLength + 20));

        var result = await CreateService(db, seller.Id).StartAsync(StartRequest((bottle.Id, 1)), CancellationToken.None);

        Assert.Equal(AuctionLimits.MaxTitleLength, result.Data!.Title.Length);
    }

    /// <summary>
    /// The catalog's names often leave the brand out, so an untitled auction of a bottle picked from it was called "16
    /// Year Old", on its card and in every notification about it (#259). It is named with the product's brand.
    /// </summary>
    [Fact]
    public async Task StartAsync_WhenAnUntitledLotsBottleHasABrandedProduct_NamesItWithTheBrand() =>
        Assert.Equal("Lagavulin · 16 Year Old", await UntitledLotOfAsync(db => SeedProduct(db, "16 Year Old", "Lagavulin")));

    /// <summary>A product with no brand of its own is named by its live distillery, as in the catalog (#259).</summary>
    [Fact]
    public async Task StartAsync_WhenAnUntitledLotsProductHasNoBrand_NamesItWithTheDistillery() =>
        Assert.Equal(
            "Lagavulin · 16 Year Old",
            await UntitledLotOfAsync(db => SeedProduct(db, "16 Year Old", distillery: new Distillery { Name = "Lagavulin" })));

    /// <summary>With no brand and no live distillery there is nothing to add: the bottle's own name stays (#259).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartAsync_WhenAnUntitledLotsProductHasNothingToNameItWith_TakesTheBottlesName(bool withDeletedDistillery) =>
        Assert.Equal(
            "16 Year Old",
            await UntitledLotOfAsync(db => SeedProduct(
                db, "16 Year Old", distillery: withDeletedDistillery ? new Distillery { Name = "Closed", IsDeleted = true } : null)));

    /// <summary>
    /// A name that already starts with the brand does not say it twice (#259), also when spaces were typed around it.
    /// </summary>
    [Theory]
    [InlineData("Roku Gin")]
    [InlineData("  Roku Gin  ")]
    public async Task StartAsync_WhenAnUntitledLotsNameStartsWithTheBrand_DoesNotRepeatIt(string bottleName) =>
        Assert.Equal("Roku Gin", await UntitledLotOfAsync(db => SeedProduct(db, "Roku Gin", "roku"), bottleName));

    /// <summary>The brand counts towards the title's limit too (#259).</summary>
    [Fact]
    public async Task StartAsync_WhenTheNameWithItsBrandIsLongerThanATitle_CutsItToTheLimit()
    {
        var title = await UntitledLotOfAsync(
            db => SeedProduct(db, "Long", "Lagavulin"), new string('x', AuctionLimits.MaxTitleLength));

        Assert.StartsWith("Lagavulin · xxx", title);
        Assert.Equal(AuctionLimits.MaxTitleLength, title.Length);
    }

    /// <summary>The seller's own title is never changed (#259).</summary>
    [Fact]
    public async Task StartAsync_WhenTheSellerGaveATitle_AddsNoBrandToIt() =>
        Assert.Equal(
            "From my shelf",
            await UntitledLotOfAsync(db => SeedProduct(db, "16 Year Old", "Lagavulin"), title: "From my shelf"));

    /// <summary>The title of a started auction of one bottle, linked to the product <paramref name="seedProduct"/> seeds.</summary>
    private static async Task<string> UntitledLotOfAsync(
        Func<AppDbContext, Product> seedProduct, string bottleName = "16 Year Old", string? title = null)
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, name: bottleName, productId: seedProduct(db).Id);
        var request = StartRequest((bottle.Id, 1));
        request.Title = title;

        var result = await CreateService(db, seller.Id).StartAsync(request, CancellationToken.None);

        Assert.Equal((await OtherContext(db).Auctions.SingleAsync()).Title, result.Data!.Title);
        return result.Data!.Title;
    }

    [Fact]
    public async Task StartAsync_TrimsTheTextsAndKeepsThePricesAndTheLotsOrder()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var second = SeedBottle(db, seller.Id, name: "Second");
        var first = SeedBottle(db, seller.Id, name: "First");
        var request = StartRequest((first.Id, 1), (second.Id, 1));
        request.Title = "  Two drams  ";
        request.Description = "  From my shelf  ";
        request.MinIncrement = 10m;
        request.ReservePrice = 300m;

        var result = await CreateService(db, seller.Id).StartAsync(request, CancellationToken.None);

        var auction = await db.Auctions.SingleAsync();
        Assert.Equal("Two drams", auction.Title);
        Assert.Equal("From my shelf", auction.Description);
        Assert.Equal(10m, auction.MinIncrement);
        Assert.Equal(300m, auction.ReservePrice);
        Assert.Equal(["First", "Second"], result.Data!.Items.Select(i => i.Name));
    }

    [Fact]
    public async Task StartAsync_WhenTheDescriptionIsBlank_StoresNone()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var request = StartRequest((bottle.Id, 1));
        request.Description = "  ";

        await CreateService(db, seller.Id).StartAsync(request, CancellationToken.None);

        Assert.Null((await db.Auctions.SingleAsync()).Description);
    }

    [Fact]
    public async Task StartAsync_WhenTheBottleIsListed_TakesTheReservedBottlesOffSale()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, quantity: 3, forSaleQuantity: 2);

        await CreateService(db, seller.Id).StartAsync(StartRequest((bottle.Id, 2)), CancellationToken.None);

        var stored = await OtherContext(db).Bottles.SingleAsync();
        Assert.Equal(2, stored.ReservedQuantity);
        Assert.False(stored.IsForSale);
        Assert.Equal(0, stored.ForSaleQuantity);
        Assert.Null(stored.AskingPrice);
    }

    [Fact]
    public async Task StartAsync_WhenAnotherDealTookABottleOfTheLot_RollsEveryReservationBack()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var free = SeedBottle(db, seller.Id, quantity: 2);
        var taken = SeedBottle(db, seller.Id, quantity: 1, reservedQuantity: 1);

        var result = await CreateService(db, seller.Id).StartAsync(StartRequest((free.Id, 2), (taken.Id, 1)), CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(AuctionErrorReasons.NoBottleLeft, result.Reason);
        await using var other = OtherContext(db);
        Assert.Equal(0, (await other.Bottles.SingleAsync(b => b.Id == free.Id)).ReservedQuantity);
        Assert.Empty(other.Auctions);
    }

    /// <summary>The spec's race: an offer's accept takes the last free bottle first, so the start answers NoBottleLeft.</summary>
    [Fact]
    public async Task StartAsync_AfterAnOffersAcceptTookTheLastFreeBottle_AnswersNoBottleLeft()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id);
        var offer = SeedPendingOffer(db, bottle.Id, buyer.Id, seller.Id);

        var accepted = await CreateOfferService(db, seller.Id).AcceptAsync(offer.Id, CancellationToken.None);
        var started = await CreateService(db, seller.Id).StartAsync(StartRequest((bottle.Id, 1)), CancellationToken.None);

        Assert.True(accepted.Success);
        Assert.Equal(AuctionErrorReasons.NoBottleLeft, started.Reason);
        Assert.Equal(1, (await OtherContext(db).Bottles.SingleAsync()).ReservedQuantity);
    }

    /// <summary>The other order of the same race: the auction reserved the bottle first, so the accept answers NoBottleLeft.</summary>
    [Fact]
    public async Task StartAsync_BeforeAnOffersAccept_LeavesTheAcceptNoBottle()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id);
        var offer = SeedPendingOffer(db, bottle.Id, buyer.Id, seller.Id);

        var started = await CreateService(db, seller.Id).StartAsync(StartRequest((bottle.Id, 1)), CancellationToken.None);
        var accepted = await CreateOfferService(db, seller.Id).AcceptAsync(offer.Id, CancellationToken.None);

        Assert.True(started.Success);
        Assert.Equal(OfferErrorReasons.NoBottleLeft, accepted.Reason);
        Assert.Equal(1, (await OtherContext(db).Bottles.SingleAsync()).ReservedQuantity);
    }

    [Fact]
    public async Task StartAsync_TellsTheSellersFollowers()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var follower = SeedUser(db, "Follower");
        SeedFollow(db, follower.Id, seller.Id);
        var bottle = SeedBottle(db, seller.Id);
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, seller.Id, notificationService: notifications.Object)
            .StartAsync(StartRequest((bottle.Id, 1)), CancellationToken.None);

        notifications.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(new[] { follower.Id })),
            NotificationType.AuctionStarted, result.Data!.Id, "Lagavulin 16", CancellationToken.None), Times.Once);
    }

    /// <summary>
    /// A follower and a collector with a matching wish were told about an auction of "16 Year Old", with no brand, while a
    /// sale listing of the same bottle names it with one (#259).
    /// </summary>
    [Fact]
    public async Task StartAsync_WhenAnUntitledLotsBottleHasABrandedProduct_TellsOthersItsNameWithTheBrand()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var follower = SeedUser(db, "Follower");
        var wisher = SeedUser(db, "Wisher");
        SeedFollow(db, follower.Id, seller.Id);
        var product = SeedProduct(db, "16 Year Old", "Lagavulin");
        SeedWish(db, wisher.Id, productId: product.Id);
        var bottle = SeedBottle(db, seller.Id, name: "16 Year Old", productId: product.Id);
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, seller.Id, notificationService: notifications.Object)
            .StartAsync(StartRequest((bottle.Id, 1)), CancellationToken.None);

        foreach (var (userId, type) in new[]
        {
            (follower.Id, NotificationType.AuctionStarted),
            (wisher.Id, NotificationType.AuctionWishListMatch),
        })
        {
            notifications.Verify(n => n.CreateBulkAsync(
                It.Is<IEnumerable<Guid>>(ids => Same(ids, userId)),
                type, result.Data!.Id, "Lagavulin · 16 Year Old", CancellationToken.None), Times.Once);
        }
    }

    private static void SeedWish(
        AppDbContext db, Guid userId, Guid? productId = null, SpiritCategory? category = null, bool isDeleted = false)
    {
        db.WishListItems.Add(new WishListItem { UserId = userId, ProductId = productId, Category = category, IsDeleted = isDeleted });
        db.SaveChanges();
    }

    [Fact]
    public async Task StartAsync_TellsOnceEachCollectorWhoseWishABottleOfTheLotFulfils()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var productWisher = SeedUser(db, "Product wisher");
        var rumWisher = SeedUser(db, "Rum wisher");
        var bothWisher = SeedUser(db, "Both wisher");
        var cognacWisher = SeedUser(db, "Cognac wisher");
        var formerWisher = SeedUser(db, "Former wisher");
        var product = SeedProduct(db);
        var whisky = SeedBottle(db, seller.Id, productId: product.Id);
        var rum = SeedBottle(db, seller.Id, name: "Foursquare 2004", category: SpiritCategory.Rum);
        SeedWish(db, productWisher.Id, productId: product.Id);
        SeedWish(db, rumWisher.Id, category: SpiritCategory.Rum);
        SeedWish(db, bothWisher.Id, category: SpiritCategory.Whisky);
        SeedWish(db, bothWisher.Id, category: SpiritCategory.Rum);
        SeedWish(db, cognacWisher.Id, category: SpiritCategory.Cognac);
        SeedWish(db, formerWisher.Id, category: SpiritCategory.Rum, isDeleted: true);
        SeedWish(db, seller.Id, category: SpiritCategory.Whisky);
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, seller.Id, notificationService: notifications.Object)
            .StartAsync(StartRequest((whisky.Id, 1), (rum.Id, 1)), CancellationToken.None);

        notifications.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => Same(ids, productWisher.Id, rumWisher.Id, bothWisher.Id)),
            NotificationType.AuctionWishListMatch, result.Data!.Id, "The lot", CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task StartAsync_WhenNobodyWishesForTheLot_TellsNobody()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var other = SeedUser(db, "Other");
        SeedWish(db, other.Id, category: SpiritCategory.Gin);
        var bottle = SeedBottle(db, seller.Id);
        var notifications = new Mock<INotificationService>();

        await CreateService(db, seller.Id, notificationService: notifications.Object)
            .StartAsync(StartRequest((bottle.Id, 1)), CancellationToken.None);

        notifications.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => !ids.Any()),
            NotificationType.AuctionWishListMatch, It.IsAny<Guid?>(), It.IsAny<string?>(), CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task StartAsync_AnswersTheSellersView()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var request = StartRequest((bottle.Id, 1));
        request.ReservePrice = 250m;

        var result = await CreateService(db, seller.Id).StartAsync(request, CancellationToken.None);

        Assert.Equal(250m, result.Data!.ReservePrice);
        Assert.False(result.Data.ReserveMet);
        Assert.True(result.Data.CanEdit);
        Assert.Equal(100m, result.Data.NextMinimumBid);
    }

    // ---------- EditAsync ----------

    [Fact]
    public async Task EditAsync_WhenRunningWithoutBids_ChangesTheTextsAndPrices()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], reservePrice: 500m, minIncrement: 5m);

        var result = await CreateService(db, seller.Id).EditAsync(auction.Id, new EditAuctionRequest
        {
            Title = " Renamed ",
            Description = " Now with a box ",
            StartingPrice = 150m,
            MinIncrement = null,
            ReservePrice = null,
        }, CancellationToken.None);

        Assert.True(result.Success);
        var stored = await OtherContext(db).Auctions.SingleAsync();
        Assert.Equal(("Renamed", "Now with a box", 150m), (stored.Title, stored.Description, stored.StartingPrice));
        Assert.Null(stored.MinIncrement);
        Assert.Null(stored.ReservePrice);
        Assert.True(result.Data!.IncrementIsAutomatic);
    }

    [Fact]
    public async Task EditAsync_WhenTheTitleIsBlankForOneEntry_TakesTheFirstBottlesName()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, name: "Brora 30", reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "Old title");

        var result = await CreateService(db, seller.Id).EditAsync(
            auction.Id, new EditAuctionRequest { Title = null, StartingPrice = 100m }, CancellationToken.None);

        Assert.Equal("Brora 30", result.Data!.Title);
    }

    /// <summary>Emptying the title names the auction as an untitled start does, with the brand (#259).</summary>
    [Fact]
    public async Task EditAsync_WhenTheTitleIsBlankAndTheBottleHasABrandedProduct_NamesItWithTheBrand()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var product = SeedProduct(db, "16 Year Old", "Lagavulin");
        var bottle = SeedBottle(db, seller.Id, name: "16 Year Old", reservedQuantity: 1, productId: product.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "Old title");

        var result = await CreateService(db, seller.Id).EditAsync(
            auction.Id, new EditAuctionRequest { Title = " ", StartingPrice = 100m }, CancellationToken.None);

        Assert.Equal("Lagavulin · 16 Year Old", result.Data!.Title);
    }

    /// <summary>A bid placed after the decorator looked: the edit changes nothing (the spec's "edit loses to a bid").</summary>
    [Fact]
    public async Task EditAsync_WhenABidCameFirst_AnswersHasBidsAndChangesNothing()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        await CreateService(db, bidder.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 100m }, CancellationToken.None);

        var result = await CreateService(db, seller.Id).EditAsync(
            auction.Id, new EditAuctionRequest { Title = "Cheaper", StartingPrice = 50m }, CancellationToken.None);

        Assert.Equal(AuctionErrorReasons.HasBids, result.Reason);
        Assert.Equal(100m, (await OtherContext(db).Auctions.SingleAsync()).StartingPrice);
    }

    [Fact]
    public async Task EditAsync_WhenTheAuctionEndedMeanwhile_AnswersAuctionEnded()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], endsAt: Now.AddMinutes(-1));

        var result = await CreateService(db, seller.Id).EditAsync(
            auction.Id, new EditAuctionRequest { Title = "Late", StartingPrice = 50m }, CancellationToken.None);

        Assert.Equal(AuctionErrorReasons.AuctionEnded, result.Reason);
    }

    // ---------- CancelAsync ----------

    [Fact]
    public async Task CancelAsync_WhenRunningWithoutBids_CancelsItAndFreesEveryBottle()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var first = SeedBottle(db, seller.Id, quantity: 3, reservedQuantity: 2);
        var second = SeedBottle(db, seller.Id, quantity: 1, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(first.Id, 2), (second.Id, 1)]);

        var result = await CreateService(db, seller.Id).CancelAsync(auction.Id, CancellationToken.None);

        Assert.Equal(AuctionStatus.Cancelled, result.Data!.Status);
        await using var other = OtherContext(db);
        var stored = await other.Auctions.SingleAsync();
        Assert.Equal(Now, stored.CancelledAt);
        Assert.False(stored.CancelledByAdmin);
        Assert.All(await other.Bottles.ToListAsync(), b => Assert.Equal(0, b.ReservedQuantity));
        Assert.Equal(3, (await other.Bottles.SingleAsync(b => b.Id == first.Id)).Quantity);
    }

    /// <summary>The spec's "cancel loses to a bid": the bottles stay reserved for the running auction.</summary>
    [Fact]
    public async Task CancelAsync_WhenABidCameFirst_AnswersHasBidsAndKeepsTheBottlesReserved()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        await CreateService(db, bidder.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 100m }, CancellationToken.None);

        var result = await CreateService(db, seller.Id).CancelAsync(auction.Id, CancellationToken.None);

        Assert.Equal(AuctionErrorReasons.HasBids, result.Reason);
        await using var other = OtherContext(db);
        Assert.Equal(AuctionStatus.Active, (await other.Auctions.SingleAsync()).Status);
        Assert.Equal(1, (await other.Bottles.SingleAsync()).ReservedQuantity);
    }

    [Fact]
    public async Task CancelAsync_WhenTheAuctionWasClosedMeanwhile_AnswersAuctionEnded()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Unsold);

        var result = await CreateService(db, seller.Id).CancelAsync(auction.Id, CancellationToken.None);

        Assert.Equal(AuctionErrorReasons.AuctionEnded, result.Reason);
    }

    // ---------- AdminCancelAsync ----------

    [Fact]
    public async Task AdminCancelAsync_WithBids_CancelsFreesTheBottlesAndTellsBiddersWatchersAndTheSeller()
    {
        await using var db = CreateSqliteDbContext();
        var admin = SeedUser(db, "Admin");
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var watcher = SeedUser(db, "Watcher");
        var bottle = SeedBottle(db, seller.Id, quantity: 2, reservedQuantity: 2);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 2)], currentPrice: 120m, leadingBidderId: bidder.Id, bidsCount: 2);
        SeedBid(db, auction.Id, bidder.Id, 100m);
        SeedBid(db, auction.Id, bidder.Id, 120m);
        SeedWatch(db, auction.Id, watcher.Id);
        SeedWatch(db, auction.Id, bidder.Id);
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, admin.Id, notificationService: notifications.Object, isAdmin: true)
            .AdminCancelAsync(auction.Id, CancellationToken.None);

        Assert.Equal(AuctionStatus.Cancelled, result.Data!.Status);
        Assert.True(result.Data.CancelledByAdmin);
        Assert.Equal(0, (await OtherContext(db).Bottles.SingleAsync()).ReservedQuantity);
        notifications.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Order().SequenceEqual(new[] { bidder.Id, watcher.Id, seller.Id }.Order())),
            NotificationType.AuctionCancelled, auction.Id, "Lagavulin 16", CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task AdminCancelAsync_WhenTheJobClosedItMeanwhile_AnswersAuctionEndedAndTellsNobody()
    {
        await using var db = CreateSqliteDbContext();
        var admin = SeedUser(db, "Admin");
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold);
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, admin.Id, notificationService: notifications.Object, isAdmin: true)
            .AdminCancelAsync(auction.Id, CancellationToken.None);

        Assert.Equal(AuctionErrorReasons.AuctionEnded, result.Reason);
        notifications.VerifyNoOtherCalls();
    }

    // ---------- PlaceBidAsync ----------

    [Fact]
    public async Task PlaceBidAsync_WhenTheFirstBidIsTheStartingPrice_IsAcceptedAndTellsTheSeller()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, bidder.Id, notificationService: notifications.Object)
            .PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 100m }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(result.Data!.IsLeading);
        Assert.Equal(105m, result.Data.NextMinimumBid);
        await using var other = OtherContext(db);
        var stored = await other.Auctions.SingleAsync();
        Assert.Equal((100m, bidder.Id, 1), (stored.CurrentPrice!.Value, stored.LeadingBidderId!.Value, stored.BidsCount));
        var bid = await other.AuctionBids.SingleAsync();
        Assert.Equal((bidder.Id, 100m, Now), (bid.BidderId, bid.Amount, bid.PlacedAt));
        notifications.Verify(n => n.CreateAsync(seller.Id, NotificationType.AuctionFirstBid, auction.Id, "Lagavulin 16", CancellationToken.None), Times.Once);
        notifications.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PlaceBidAsync_WhenTheFirstBidIsBelowTheStartingPrice_AnswersBidTooLow()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);

        var result = await CreateService(db, bidder.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 99.99m }, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(AuctionErrorReasons.BidTooLow, result.Reason);
        Assert.Contains("100", result.Error);
        Assert.Empty(OtherContext(db).AuctionBids);
    }

    /// <summary>The spec's race: a bid of 210 after another of 210 is below the new minimum of 220, and nothing changes.</summary>
    [Fact]
    public async Task PlaceBidAsync_210AfterAnother210_AnswersBidTooLowWithTheMinimum220()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var first = SeedUser(db, "First");
        var second = SeedUser(db, "Second");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], currentPrice: 200m, leadingBidderId: first.Id, bidsCount: 1, minIncrement: 10m);
        SeedBid(db, auction.Id, first.Id, 200m);

        var winner = await CreateService(db, first.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 210m }, CancellationToken.None);
        var loser = await CreateService(db, second.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 210m }, CancellationToken.None);

        Assert.True(winner.Success);
        Assert.Equal(AuctionErrorReasons.BidTooLow, loser.Reason);
        Assert.Contains("220", loser.Error);
        var page = await CreateService(db, second.Id).GetAsync(auction.Id, CancellationToken.None);
        Assert.Equal(220m, page.Data!.NextMinimumBid);
        await using var other = OtherContext(db);
        var stored = await other.Auctions.SingleAsync();
        Assert.Equal((210m, first.Id, 2), (stored.CurrentPrice!.Value, stored.LeadingBidderId!.Value, stored.BidsCount));
        Assert.Equal(2, await other.AuctionBids.CountAsync());
    }

    /// <summary>A higher bid that still clears the minimum is never refused because another bid came first.</summary>
    [Fact]
    public async Task PlaceBidAsync_500AfterA210_IsAccepted()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var first = SeedUser(db, "First");
        var second = SeedUser(db, "Second");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], minIncrement: 10m);

        await CreateService(db, first.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 210m }, CancellationToken.None);
        var result = await CreateService(db, second.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 500m }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(500m, result.Data!.CurrentPrice);
        Assert.True(result.Data.IsLeading);
    }

    [Fact]
    public async Task PlaceBidAsync_WithTheAutomaticIncrement_DecidesAgainstFivePercentRoundedUp()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var first = SeedUser(db, "First");
        var second = SeedUser(db, "Second");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], currentPrice: 210m, leadingBidderId: first.Id, bidsCount: 1);
        SeedBid(db, auction.Id, first.Id, 210m);

        var tooLow = await CreateService(db, second.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 220.99m }, CancellationToken.None);
        var enough = await CreateService(db, second.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 221m }, CancellationToken.None);

        Assert.Equal(AuctionErrorReasons.BidTooLow, tooLow.Reason);
        Assert.Contains("221", tooLow.Error);
        Assert.True(enough.Success);
    }

    [Fact]
    public async Task PlaceBidAsync_OneMinuteBeforeTheEnd_MovesTheEndTwoMinutesAfterTheBid()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], endsAt: Now.AddMinutes(1));

        var result = await CreateService(db, bidder.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 100m }, CancellationToken.None);

        Assert.Equal(Now.AddMinutes(2), result.Data!.EndsAt);
    }

    [Fact]
    public async Task PlaceBidAsync_ThreeMinutesBeforeTheEnd_LeavesTheEnd()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], endsAt: Now.AddMinutes(3));

        var result = await CreateService(db, bidder.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 100m }, CancellationToken.None);

        Assert.Equal(Now.AddMinutes(3), result.Data!.EndsAt);
    }

    /// <summary>A bid after the end is refused at once, before the job closed the auction.</summary>
    [Fact]
    public async Task PlaceBidAsync_AfterTheEndBeforeTheJobRan_AnswersAuctionEnded()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], endsAt: Now);

        var result = await CreateService(db, bidder.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 1000m }, CancellationToken.None);

        Assert.Equal(AuctionErrorReasons.AuctionEnded, result.Reason);
        Assert.Equal(AuctionStatus.Active, (await OtherContext(db).Auctions.SingleAsync()).Status);
    }

    [Fact]
    public async Task PlaceBidAsync_WhenAnAdminCancelledItMeanwhile_AnswersAuctionEnded()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Cancelled);

        var result = await CreateService(db, bidder.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 1000m }, CancellationToken.None);

        Assert.Equal(AuctionErrorReasons.AuctionEnded, result.Reason);
    }

    [Fact]
    public async Task PlaceBidAsync_OverAnotherBidder_TellsTheOneOutbid()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var first = SeedUser(db, "First");
        var second = SeedUser(db, "Second");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        await CreateService(db, first.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 100m }, CancellationToken.None);
        var notifications = new Mock<INotificationService>();

        await CreateService(db, second.Id, notificationService: notifications.Object)
            .PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 105m }, CancellationToken.None);

        notifications.Verify(n => n.CreateAsync(first.Id, NotificationType.AuctionOutbid, auction.Id, "Lagavulin 16", CancellationToken.None), Times.Once);
        notifications.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PlaceBidAsync_WhenTheLeaderRaisesTheirOwnBid_TellsNobody()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        await CreateService(db, bidder.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 100m }, CancellationToken.None);
        var notifications = new Mock<INotificationService>();

        var result = await CreateService(db, bidder.Id, notificationService: notifications.Object)
            .PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = 150m }, CancellationToken.None);

        Assert.Equal(2, result.Data!.Bids.Count);
        Assert.All(result.Data.Bids, b => Assert.True(b.IsMine));
        notifications.VerifyNoOtherCalls();
    }

    // ---------- WatchAsync / UnwatchAsync ----------

    [Fact]
    public async Task WatchAsync_Twice_KeepsOneWatch()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var watcher = SeedUser(db, "Watcher");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        var service = CreateService(db, watcher.Id);

        var first = await service.WatchAsync(auction.Id, CancellationToken.None);
        var second = await service.WatchAsync(auction.Id, CancellationToken.None);

        Assert.True(first.Data);
        Assert.True(second.Data);
        var watch = await OtherContext(db).AuctionWatches.SingleAsync();
        Assert.Equal((auction.Id, watcher.Id, Now), (watch.AuctionId, watch.UserId, watch.CreatedAt));
    }

    /// <summary>Two requests of the same collector at once: the one that saves second still answers that they watch it.</summary>
    [Fact]
    public async Task WatchAsync_WhenAParallelRequestSavedTheWatchFirst_StillAnswersWatching()
    {
        var interceptor = new WatchFirstInterceptor();
        await using var db = CreateSqliteDbContext(interceptor);
        var seller = SeedUser(db, "Seller");
        var watcher = SeedUser(db, "Watcher");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        interceptor.Watch = (auction.Id, watcher.Id);

        var result = await CreateService(db, watcher.Id).WatchAsync(auction.Id, CancellationToken.None);

        Assert.True(result.Data);
        Assert.Single(OtherContext(db).AuctionWatches);
        Assert.Empty(db.ChangeTracker.Entries<AuctionWatch>());
    }

    [Fact]
    public async Task UnwatchAsync_RemovesTheWatch_AndAnswersTheSameWhenThereIsNone()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var watcher = SeedUser(db, "Watcher");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        SeedWatch(db, auction.Id, watcher.Id);
        var service = CreateService(db, watcher.Id);

        var first = await service.UnwatchAsync(auction.Id, CancellationToken.None);
        var second = await service.UnwatchAsync(auction.Id, CancellationToken.None);

        Assert.True(first.Data);
        Assert.True(second.Data);
        Assert.Empty(OtherContext(db).AuctionWatches);
    }

    // ---------- GetAsync ----------

    [Fact]
    public async Task GetAsync_ForAVisitor_ShowsPseudonymsAndHidesTheReserveTheNamesAndTheRating()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller", "/avatars/seller.jpg");
        var first = SeedUser(db, "First");
        var second = SeedUser(db, "Second");
        var distillery = new Distillery { Name = "Lagavulin" };
        db.Distilleries.Add(distillery);
        db.SaveChanges();
        var bottle = SeedBottle(db, seller.Id, quantity: 2, reservedQuantity: 2);
        bottle.DistilleryId = distillery.Id;
        bottle.Age = 16;
        bottle.VolumeMl = 700;
        db.SaveChanges();
        SeedImage(db, bottle.Id, "/uploads/bottles/old.jpg", isPrimary: true, isDeleted: true);
        SeedImage(db, bottle.Id, "/uploads/bottles/label.jpg", isPrimary: false, sortOrder: 2);
        SeedImage(db, bottle.Id, "/uploads/bottles/back.jpg", isPrimary: false, sortOrder: 1);
        SeedImage(db, bottle.Id, "/uploads/bottles/cover.jpg", sortOrder: 3);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 2)], currentPrice: 130m, leadingBidderId: first.Id,
            bidsCount: 3, reservePrice: 120m, minIncrement: 10m);
        SeedBid(db, auction.Id, first.Id, 100m, Now.AddHours(-3));
        SeedBid(db, auction.Id, second.Id, 110m, Now.AddHours(-2));
        SeedBid(db, auction.Id, first.Id, 130m, Now.AddHours(-1));
        SeedRatedOffer(db, seller.Id, first.Id);

        var page = (await CreateService(db, userId: null).GetAsync(auction.Id, CancellationToken.None)).Data!;

        Assert.Equal(("Seller", "/avatars/seller.jpg"), (page.Seller.DisplayName, page.Seller.AvatarUrl));
        Assert.Null(page.Seller.Rating);
        Assert.Null(page.ReservePrice);
        Assert.True(page.ReserveMet);
        Assert.Equal("/uploads/bottles/cover.jpg", page.CoverImageUrl);
        Assert.Equal(2, page.BottlesCount);
        var item = Assert.Single(page.Items);
        Assert.Equal(("Lagavulin", 16, 700, 2), (item.DistilleryName, item.Age!.Value, item.VolumeMl!.Value, item.Quantity));
        // Every live photo, the cover first, then in gallery order (#237).
        Assert.Equal("/uploads/bottles/cover.jpg", item.CoverImageUrl);
        Assert.Equal(["/uploads/bottles/cover.jpg", "/uploads/bottles/back.jpg", "/uploads/bottles/label.jpg"], item.ImageUrls);
        Assert.Equal([130m, 110m, 100m], page.Bids.Select(b => b.Amount));
        Assert.Equal([1, 2, 1], page.Bids.Select(b => b.BidderNumber));
        Assert.All(page.Bids, b => Assert.Null(b.BidderDisplayName));
        Assert.All(page.Bids, b => Assert.False(b.IsMine));
        Assert.Equal((10m, 140m, false), (page.MinIncrement, page.NextMinimumBid, page.IncrementIsAutomatic));
        Assert.False(page.IsLeading);
        Assert.False(page.IsWatching);
        Assert.False(page.CanEdit);
        Assert.Null(page.Deal);
        Assert.Empty(page.Deals);
        Assert.Null(page.PendingSellerDecision);
        Assert.Equal(Now, page.ServerNow);
    }

    /// <summary>
    /// A bottle picked from the catalog takes the product's name, which often leaves the brand out, and "Vida" with no
    /// distillery either said nothing about whose bottle it is. Each bottle of the lot carries its product's brand (#298).
    /// </summary>
    [Fact]
    public async Task GetAsync_WhenALotsBottleHasABrandedProduct_CarriesTheBrand() =>
        Assert.Equal("Del Maguey", await LotBottleBrandAsync(db => SeedProduct(db, "Vida", "Del Maguey")));

    /// <summary>A product with no brand of its own is named by its live distillery, as in the catalog (#298).</summary>
    [Fact]
    public async Task GetAsync_WhenALotsProductHasNoBrand_CarriesTheDistillery() =>
        Assert.Equal(
            "Lagavulin",
            await LotBottleBrandAsync(db => SeedProduct(db, "16 Year Old", distillery: new Distillery { Name = "Lagavulin" })));

    /// <summary>With no live product, or one with neither a brand nor a live distillery, there is no brand (#298).</summary>
    [Fact]
    public async Task GetAsync_WhenALotsBottleHasNoLiveBrandOrDistillery_CarriesNone()
    {
        Assert.Null(await LotBottleBrandAsync(_ => null));
        Assert.Null(await LotBottleBrandAsync(db => SeedProduct(db, "Vida")));
        Assert.Null(await LotBottleBrandAsync(db => SeedProduct(
            db, "Vida", distillery: new Distillery { Name = "Closed", IsDeleted = true })));
        Assert.Null(await LotBottleBrandAsync(db =>
        {
            var deleted = SeedProduct(db, "Vida", "Del Maguey");
            deleted.IsDeleted = true;
            db.SaveChanges();
            return deleted;
        }));
    }

    /// <summary>The brand a visitor gets for the one bottle of a lot, linked to the product <paramref name="seedProduct"/> seeds.</summary>
    private static async Task<string?> LotBottleBrandAsync(Func<AppDbContext, Product?> seedProduct)
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, name: "Vida", productId: seedProduct(db)?.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "From my shelf");

        var page = (await CreateService(db, userId: null).GetAsync(auction.Id, CancellationToken.None)).Data!;

        var item = Assert.Single(page.Items);
        Assert.Equal("Vida", item.Name);
        return item.ProductBrand;
    }

    /// <summary>
    /// The cover is the primary photo, else the first one, as on the bar and the marketplace (#237). The lot's cover is
    /// that of its first bottle with a photo, so a bottle without one does not leave the auction without a cover.
    /// </summary>
    [Fact]
    public async Task GetAsync_WhenNoPhotoIsPrimaryAndTheFirstBottleHasNone_TakesTheFirstPhotoOfTheNextBottle()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bare = SeedBottle(db, seller.Id, name: "Bare");
        var pictured = SeedBottle(db, seller.Id, name: "Pictured");
        SeedImage(db, pictured.Id, "/uploads/bottles/second.jpg", isPrimary: false, sortOrder: 2);
        SeedImage(db, pictured.Id, "/uploads/bottles/first.jpg", isPrimary: false, sortOrder: 1);
        var auction = SeedAuction(db, seller.Id, [(bare.Id, 1), (pictured.Id, 1)], title: "Pair");

        var page = (await CreateService(db, userId: null).GetAsync(auction.Id, CancellationToken.None)).Data!;
        var card = Assert.Single((await CreateService(db, userId: null)
            .ListActiveAsync(new AuctionListQuery(), CancellationToken.None)).Data!.Items);

        Assert.Equal("/uploads/bottles/first.jpg", page.CoverImageUrl);
        Assert.Equal("/uploads/bottles/first.jpg", card.CoverImageUrl);
        Assert.Equal(["Bare", "Pictured"], page.Items.Select(i => i.Name));
        Assert.Null(page.Items[0].CoverImageUrl);
        Assert.Empty(page.Items[0].ImageUrls);
        Assert.Equal("/uploads/bottles/first.jpg", page.Items[1].CoverImageUrl);
        Assert.Equal(["/uploads/bottles/first.jpg", "/uploads/bottles/second.jpg"], page.Items[1].ImageUrls);
    }

    [Fact]
    public async Task GetAsync_ForABidder_ShowsTheirBidsTheLeadTheWatchAndTheSellersRating()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var distillery = new Distillery { Name = "Gone", IsDeleted = true };
        db.Distilleries.Add(distillery);
        db.SaveChanges();
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        bottle.DistilleryId = distillery.Id;
        db.SaveChanges();
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], currentPrice: 100m, leadingBidderId: bidder.Id, bidsCount: 1, reservePrice: 150m);
        SeedBid(db, auction.Id, bidder.Id, 100m);
        SeedWatch(db, auction.Id, bidder.Id);
        SeedRatedOffer(db, seller.Id, bidder.Id);

        var page = (await CreateService(db, bidder.Id).GetAsync(auction.Id, CancellationToken.None)).Data!;

        Assert.True(page.IsLeading);
        Assert.True(page.IsWatching);
        Assert.True(Assert.Single(page.Bids).IsMine);
        Assert.False(page.ReserveMet);
        Assert.Null(page.ReservePrice);
        Assert.Null(page.Items[0].DistilleryName);
        Assert.Null(page.CoverImageUrl);
        Assert.Equal(4d, page.Seller.Rating!.Average);
        Assert.Equal(1, page.Seller.Rating.Count);
    }

    [Fact]
    public async Task GetAsync_WithoutAReserve_SaysNothingAboutIt()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);

        var page = (await CreateService(db, seller.Id).GetAsync(auction.Id, CancellationToken.None)).Data!;

        Assert.Null(page.ReserveMet);
        Assert.Null(page.ReservePrice);
        Assert.Equal((5m, 100m, true), (page.MinIncrement, page.NextMinimumBid, page.IncrementIsAutomatic));
        Assert.Equal(100m, page.CurrentPrice);
    }

    [Fact]
    public async Task GetAsync_ForTheSeller_NamesTheBiddersAndShowsTheReserve()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], currentPrice: 100m, leadingBidderId: bidder.Id, bidsCount: 1, reservePrice: 90m);
        SeedBid(db, auction.Id, bidder.Id, 100m);

        var page = (await CreateService(db, seller.Id).GetAsync(auction.Id, CancellationToken.None)).Data!;

        Assert.Equal("Bidder", Assert.Single(page.Bids).BidderDisplayName);
        Assert.Equal(90m, page.ReservePrice);
        Assert.False(page.CanEdit);
    }

    [Fact]
    public async Task GetAsync_ForTheSellerAfterTheEnd_CannotEdit()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var running = SeedAuction(db, seller.Id, [(bottle.Id, 1)], endsAt: Now.AddSeconds(-1));
        var cancelled = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Cancelled);

        var service = CreateService(db, seller.Id);

        Assert.False((await service.GetAsync(running.Id, CancellationToken.None)).Data!.CanEdit);
        Assert.False((await service.GetAsync(cancelled.Id, CancellationToken.None)).Data!.CanEdit);
    }

    [Fact]
    public async Task GetAsync_ForTheBuyer_ShowsTheirOwnDealOnly()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var winner = SeedUser(db, "Winner");
        var next = SeedUser(db, "Next");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold, currentPrice: 200m, leadingBidderId: winner.Id, bidsCount: 2);
        SeedBid(db, auction.Id, next.Id, 150m);
        SeedBid(db, auction.Id, winner.Id, 200m);
        SeedDeal(db, auction.Id, winner.Id, 200m, AuctionDealStatus.Cancelled, createdAt: Now.AddHours(-5),
            cancelledByBuyer: true, cancelledAt: Now.AddHours(-4), sellerDecisionDueAt: Now.AddHours(44), sellerDecidedAt: Now.AddHours(-3));
        var offered = SeedDeal(db, auction.Id, next.Id, 150m, AuctionDealStatus.Offered, createdAt: Now.AddHours(-3), answerDueAt: Now.AddHours(45));

        var winnersPage = (await CreateService(db, winner.Id).GetAsync(auction.Id, CancellationToken.None)).Data!;
        var nextPage = (await CreateService(db, next.Id).GetAsync(auction.Id, CancellationToken.None)).Data!;

        Assert.Equal(AuctionDealStatus.Cancelled, winnersPage.Deal!.Status);
        Assert.Equal(Now.AddHours(-4).AddDays(14), winnersPage.Deal.RatingClosesAt);
        Assert.Null(winnersPage.Deal.SellerDecisionDueAt);
        Assert.Empty(winnersPage.Deals);
        Assert.Null(winnersPage.PendingSellerDecision);
        Assert.Equal(offered.Id, nextPage.Deal!.Id);
        Assert.Equal(("Next", 150m, "EUR"), (nextPage.Deal.BuyerDisplayName, nextPage.Deal.Price, nextPage.Deal.Currency));
        Assert.Equal(Now.AddHours(45), nextPage.Deal.AnswerDueAt);
        Assert.Null(nextPage.Deal.RatingClosesAt);
    }

    private static void SeedDealRating(AppDbContext db, AuctionDeal deal, Guid raterId, Guid ratedUserId, DealRole ratedAs, int stars)
    {
        db.DealRatings.Add(new DealRating
        {
            AuctionDealId = deal.Id,
            RaterId = raterId,
            RatedUserId = ratedUserId,
            RatedAs = ratedAs,
            Stars = stars,
        });
        db.SaveChanges();
    }

    [Fact]
    public async Task GetAsync_ForEachSideOfTheDeal_ShowsTheirOwnRatingOnly()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var winner = SeedUser(db, "Winner");
        var bottle = SeedBottle(db, seller.Id, isDeleted: true);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold, currentPrice: 200m, leadingBidderId: winner.Id, bidsCount: 1);
        SeedBid(db, auction.Id, winner.Id, 200m);
        var deal = SeedDeal(db, auction.Id, winner.Id, 200m, AuctionDealStatus.Completed, completedAt: Now.AddHours(-2));
        SeedDealRating(db, deal, winner.Id, seller.Id, DealRole.Seller, 4);

        var winnersPage = (await CreateService(db, winner.Id).GetAsync(auction.Id, CancellationToken.None)).Data!;
        var sellersPage = (await CreateService(db, seller.Id).GetAsync(auction.Id, CancellationToken.None)).Data!;

        Assert.Equal((4, DealRole.Seller, false), (winnersPage.Deal!.MyRating!.Stars, winnersPage.Deal.MyRating.RatedAs, winnersPage.Deal.MyRating.IsShown));
        Assert.Null(sellersPage.Deal!.MyRating);
        Assert.Null(Assert.Single(sellersPage.Deals).MyRating);
    }

    /// <summary>
    /// Whether a rating shows was decided by the machine's clock, not the service's (#265): the test above failed on
    /// every run once 14 days had really passed since its deal.
    /// </summary>
    [Theory]
    [InlineData(13, false)]
    [InlineData(14, true)]
    public async Task GetAsync_DecidesByTheServicesClockWhetherARatingShows(int daysAfterTheDeal, bool isShown)
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var winner = SeedUser(db, "Winner");
        var bottle = SeedBottle(db, seller.Id, isDeleted: true);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold, currentPrice: 200m, leadingBidderId: winner.Id, bidsCount: 1);
        SeedBid(db, auction.Id, winner.Id, 200m);
        var deal = SeedDeal(db, auction.Id, winner.Id, 200m, AuctionDealStatus.Completed, completedAt: Now);
        SeedDealRating(db, deal, winner.Id, seller.Id, DealRole.Seller, 4);
        var clock = Clock();
        clock.Advance(TimeSpan.FromDays(daysAfterTheDeal));

        var page = (await CreateService(db, winner.Id, clock).GetAsync(auction.Id, CancellationToken.None)).Data!;

        Assert.Equal(isShown, page.Deal!.MyRating!.IsShown);
        Assert.Equal(isShown ? 1 : null, page.Seller.Rating?.Count);
    }

    [Fact]
    public async Task GetAsync_WhenBothSidesRated_ShowsTheSellerTheirRatingAsShownOnEveryDeal()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var winner = SeedUser(db, "Winner");
        var bottle = SeedBottle(db, seller.Id, isDeleted: true);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold, currentPrice: 200m, leadingBidderId: winner.Id, bidsCount: 1);
        SeedBid(db, auction.Id, winner.Id, 200m);
        var deal = SeedDeal(db, auction.Id, winner.Id, 200m, AuctionDealStatus.Completed, completedAt: Now.AddHours(-2));
        SeedDealRating(db, deal, winner.Id, seller.Id, DealRole.Seller, 4);
        SeedDealRating(db, deal, seller.Id, winner.Id, DealRole.Buyer, 5);

        var page = (await CreateService(db, seller.Id).GetAsync(auction.Id, CancellationToken.None)).Data!;

        Assert.Equal((5, true), (page.Deal!.MyRating!.Stars, page.Deal.MyRating.IsShown));
        Assert.Equal(5, Assert.Single(page.Deals).MyRating!.Stars);
    }

    [Fact]
    public async Task GetAsync_ForTheSeller_ShowsTheLatestDealEveryDealAndThePendingDecision()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var winner = SeedUser(db, "Winner");
        var second = SeedUser(db, "Second");
        var third = SeedUser(db, "Third");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold, currentPrice: 300m, leadingBidderId: winner.Id, bidsCount: 4);
        SeedBid(db, auction.Id, third.Id, 100m);
        SeedBid(db, auction.Id, second.Id, 150m);
        SeedBid(db, auction.Id, third.Id, 200m);
        SeedBid(db, auction.Id, winner.Id, 300m);
        SeedDeal(db, auction.Id, winner.Id, 300m, AuctionDealStatus.Cancelled, createdAt: Now.AddHours(-10),
            cancelledByBuyer: true, cancelledAt: Now.AddHours(-9), sellerDecisionDueAt: Now.AddHours(39), sellerDecidedAt: Now.AddHours(-8));
        var declined = SeedDeal(db, auction.Id, third.Id, 200m, AuctionDealStatus.Declined, createdAt: Now.AddHours(-8),
            answerDueAt: Now.AddHours(40), sellerDecisionDueAt: Now.AddHours(47));

        var page = (await CreateService(db, seller.Id).GetAsync(auction.Id, CancellationToken.None)).Data!;

        Assert.Equal(declined.Id, page.Deal!.Id);
        Assert.Equal(Now.AddHours(47), page.Deal.SellerDecisionDueAt);
        Assert.Equal([declined.Id], page.Deals.Take(1).Select(d => d.Id));
        Assert.Equal(2, page.Deals.Count);
        Assert.NotNull(page.PendingSellerDecision);
        Assert.Equal(Now.AddHours(47), page.PendingSellerDecision!.DueAt);
        Assert.Equal((second.Id, 2, "Second", 150m),
            (page.PendingSellerDecision.NextBidderId!.Value, page.PendingSellerDecision.NextBidderNumber!.Value,
             page.PendingSellerDecision.NextBidderDisplayName, page.PendingSellerDecision.NextPrice!.Value));
    }

    [Fact]
    public async Task GetAsync_ForTheSeller_WhenNoBidderIsLeft_ShowsTheDecisionWithoutANextBidder()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var winner = SeedUser(db, "Winner");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold, currentPrice: 300m, leadingBidderId: winner.Id, bidsCount: 1);
        SeedBid(db, auction.Id, winner.Id, 300m);
        SeedDeal(db, auction.Id, winner.Id, 300m, AuctionDealStatus.Cancelled, cancelledByBuyer: true,
            cancelledAt: Now, sellerDecisionDueAt: Now.AddHours(48));

        var decision = (await CreateService(db, seller.Id).GetAsync(auction.Id, CancellationToken.None)).Data!.PendingSellerDecision!;

        Assert.Equal(Now.AddHours(48), decision.DueAt);
        Assert.Null(decision.NextBidderId);
        Assert.Null(decision.NextBidderNumber);
        Assert.Null(decision.NextBidderDisplayName);
        Assert.Null(decision.NextPrice);
    }

    public static TheoryData<AuctionDealStatus, bool, bool, bool> DecisionCases => new()
    {
        // status, cancelled by the buyer, the seller decided, pending
        { AuctionDealStatus.Cancelled, true, false, true },
        { AuctionDealStatus.Cancelled, false, false, false },
        { AuctionDealStatus.Cancelled, true, true, false },
        { AuctionDealStatus.Declined, false, false, true },
        { AuctionDealStatus.Expired, false, false, true },
        { AuctionDealStatus.Expired, false, true, false },
        { AuctionDealStatus.AwaitingReceipt, false, false, false },
        { AuctionDealStatus.Completed, false, false, false },
        { AuctionDealStatus.Offered, false, false, false },
    };

    [Theory]
    [MemberData(nameof(DecisionCases))]
    public async Task GetAsync_ForTheSeller_AsksForADecisionOnlyWhenTheLatestDealAwaitsOne(
        AuctionDealStatus status, bool cancelledByBuyer, bool decided, bool pending)
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold, currentPrice: 300m, leadingBidderId: buyer.Id, bidsCount: 1);
        SeedBid(db, auction.Id, buyer.Id, 300m);
        SeedDeal(db, auction.Id, buyer.Id, 300m, status, cancelledByBuyer: cancelledByBuyer,
            sellerDecisionDueAt: Now.AddHours(48), sellerDecidedAt: decided ? Now : null);

        var page = (await CreateService(db, seller.Id).GetAsync(auction.Id, CancellationToken.None)).Data!;

        Assert.Equal(pending, page.PendingSellerDecision is not null);
    }

    [Fact]
    public async Task GetAsync_ForTheSellerOfAnAuctionNotSold_AsksForNoDecision()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Cancelled);
        SeedDeal(db, auction.Id, buyer.Id, 300m, AuctionDealStatus.Cancelled, cancelledByBuyer: true, sellerDecisionDueAt: Now.AddHours(48));

        var page = (await CreateService(db, seller.Id).GetAsync(auction.Id, CancellationToken.None)).Data!;

        Assert.Null(page.PendingSellerDecision);
    }

    [Fact]
    public async Task GetAsync_ForTheSellerOfASoldAuctionWithoutADeal_AsksForNoDecision()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold);

        var page = (await CreateService(db, seller.Id).GetAsync(auction.Id, CancellationToken.None)).Data!;

        Assert.Null(page.Deal);
        Assert.Null(page.PendingSellerDecision);
    }

    [Fact]
    public async Task GetAsync_ForAnotherCollector_ShowsNoDeal()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var stranger = SeedUser(db, "Stranger");
        var bottle = SeedBottle(db, seller.Id, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold);
        SeedDeal(db, auction.Id, buyer.Id, 100m, AuctionDealStatus.AwaitingReceipt);

        var page = (await CreateService(db, stranger.Id).GetAsync(auction.Id, CancellationToken.None)).Data!;

        Assert.Null(page.Deal);
        Assert.Empty(page.Deals);
    }

    // ---------- ListActiveAsync ----------

    [Fact]
    public async Task ListActiveAsync_ListsTheRunningAuctionsTheSoonestToEndFirst()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, quantity: 9, reservedQuantity: 6);
        var other = SeedBottle(db, seller.Id, name: "Second");
        SeedImage(db, other.Id, "/uploads/bottles/second.jpg");
        SeedImage(db, bottle.Id, "/uploads/bottles/first.jpg");
        var later = SeedAuction(db, seller.Id, [(bottle.Id, 2), (other.Id, 1)], title: "Later", endsAt: Now.AddDays(2), currentPrice: 120m, bidsCount: 1);
        var sooner = SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "Sooner", endsAt: Now.AddHours(1));
        SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "Ended", endsAt: Now.AddSeconds(-1));
        SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "Sold", status: AuctionStatus.Sold);
        SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "Deleted", isDeleted: true);

        var page = (await CreateService(db, userId: null).ListActiveAsync(new AuctionListQuery(), CancellationToken.None)).Data!;

        Assert.Equal(["Sooner", "Later"], page.Items.Select(c => c.Title));
        Assert.False(page.HasMore);
        var card = page.Items[1];
        Assert.Equal((later.Id, 3, 120m, 1, "/uploads/bottles/first.jpg"), (card.Id, card.BottlesCount, card.CurrentPrice, card.BidsCount, card.CoverImageUrl));
        Assert.Equal(100m, page.Items[0].CurrentPrice);
        Assert.Equal(sooner.Id, page.Items[0].Id);
        Assert.All(page.Items, c => Assert.Null(c.Deal));
    }

    [Fact]
    public async Task ListActiveAsync_WithACategory_ListsTheAuctionsWithABottleOfIt()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var whisky = SeedBottle(db, seller.Id);
        var rum = SeedBottle(db, seller.Id, name: "Rum", category: SpiritCategory.Rum);
        SeedAuction(db, seller.Id, [(whisky.Id, 1)], title: "Whisky only");
        SeedAuction(db, seller.Id, [(whisky.Id, 1), (rum.Id, 1)], title: "Mixed");

        var page = (await CreateService(db, userId: null).ListActiveAsync(
            new AuctionListQuery { Category = SpiritCategory.Rum }, CancellationToken.None)).Data!;

        Assert.Equal(["Mixed"], page.Items.Select(c => c.Title));
    }

    [Fact]
    public async Task ListActiveAsync_PagesWithOneRowMoreThanThePage()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        for (var i = 1; i <= 3; i++)
            SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: $"A{i}", endsAt: Now.AddHours(i));

        var service = CreateService(db, userId: null);
        var first = (await service.ListActiveAsync(new AuctionListQuery { Page = 1, PageSize = 2 }, CancellationToken.None)).Data!;
        var second = (await service.ListActiveAsync(new AuctionListQuery { Page = 2, PageSize = 2 }, CancellationToken.None)).Data!;

        Assert.Equal(["A1", "A2"], first.Items.Select(c => c.Title));
        Assert.True(first.HasMore);
        Assert.Equal(["A3"], second.Items.Select(c => c.Title));
        Assert.False(second.HasMore);
    }

    // ---------- ListSellingAsync / ListBiddingAsync ----------

    [Fact]
    public async Task ListSellingAsync_ListsTheCallersAuctionsNewestFirstWithTheLatestDeal()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var someoneElse = SeedUser(db, "Someone else");
        var buyer = SeedUser(db, "Buyer");
        var bottle = SeedBottle(db, seller.Id);
        var theirs = SeedBottle(db, someoneElse.Id);
        var old = SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "Old", status: AuctionStatus.Sold, createdAt: Now.AddDays(-5));
        SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "New", createdAt: Now.AddDays(-1));
        SeedAuction(db, someoneElse.Id, [(theirs.Id, 1)], title: "Theirs");
        SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "Deleted", isDeleted: true);
        SeedDeal(db, old.Id, buyer.Id, 100m, AuctionDealStatus.Cancelled, createdAt: Now.AddDays(-4), cancelledAt: Now.AddDays(-4));
        var latest = SeedDeal(db, old.Id, someoneElse.Id, 90m, AuctionDealStatus.AwaitingReceipt, createdAt: Now.AddDays(-3));

        var cards = (await CreateService(db, seller.Id).ListSellingAsync(CancellationToken.None)).Data!;

        Assert.Equal(["New", "Old"], cards.Select(c => c.Title));
        Assert.Null(cards[0].Deal);
        Assert.Equal(latest.Id, cards[1].Deal!.Id);
    }

    [Fact]
    public async Task ListBiddingAsync_ListsWhatTheCallerBidOnOrWatchesRunningFirstWithTheirDealAndRating()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var me = SeedUser(db, "Me");
        var bottle = SeedBottle(db, seller.Id, quantity: 9);
        var watched = SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "Watched", endsAt: Now.AddDays(3));
        var bidOn = SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "Bid on", endsAt: Now.AddDays(1));
        var wonEarlier = SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "Won earlier", status: AuctionStatus.Sold, endsAt: Now.AddDays(-5));
        var lostLater = SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "Lost later", status: AuctionStatus.Unsold, endsAt: Now.AddDays(-1));
        SeedAuction(db, seller.Id, [(bottle.Id, 1)], title: "Not mine");
        SeedWatch(db, watched.Id, me.Id);
        SeedBid(db, bidOn.Id, me.Id, 100m);
        SeedBid(db, wonEarlier.Id, me.Id, 100m);
        SeedBid(db, lostLater.Id, me.Id, 100m);
        var deal = SeedDeal(db, wonEarlier.Id, me.Id, 100m, AuctionDealStatus.Completed, completedAt: Now, barChoice: OfferBarChoice.Pending);
        SeedDealRating(db, deal, me.Id, seller.Id, DealRole.Seller, 3);

        var cards = (await CreateService(db, me.Id).ListBiddingAsync(CancellationToken.None)).Data!;

        Assert.Equal(["Bid on", "Watched", "Lost later", "Won earlier"], cards.Select(c => c.Title));
        Assert.Equal((deal.Id, OfferBarChoice.Pending), (cards[3].Deal!.Id, cards[3].Deal!.BarChoice));
        Assert.Equal(3, cards[3].Deal!.MyRating!.Stars);
        Assert.Null(cards[0].Deal);
    }

    // ---------- AuctionQueries ----------

    [Fact]
    public async Task ForProductAsync_ListsTheRunningAuctionsWithABottleOfTheProductUpToTheLimit()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var product = SeedProduct(db);
        var linked = SeedBottle(db, seller.Id, productId: product.Id, quantity: 5);
        var unlinked = SeedBottle(db, seller.Id, name: "Other");
        SeedAuction(db, seller.Id, [(linked.Id, 1)], title: "Later", endsAt: Now.AddDays(2));
        SeedAuction(db, seller.Id, [(unlinked.Id, 1), (linked.Id, 1)], title: "Sooner", endsAt: Now.AddDays(1));
        SeedAuction(db, seller.Id, [(linked.Id, 1)], title: "Last", endsAt: Now.AddDays(3));
        SeedAuction(db, seller.Id, [(linked.Id, 1)], title: "Ended", endsAt: Now.AddDays(-1));
        SeedAuction(db, seller.Id, [(unlinked.Id, 1)], title: "Unlinked");

        var cards = await AuctionQueries.ForProductAsync(db, product.Id, 2, new AuctionQueries.Viewer(null, 5, TimeSpan.FromDays(14), Now), CancellationToken.None);

        Assert.Equal(["Sooner", "Later"], cards.Select(c => c.Title));
    }

    [Fact]
    public async Task DetailAsync_ForAMissingAuction_IsNull()
    {
        await using var db = CreateSqliteDbContext();

        var page = await AuctionQueries.DetailAsync(db, Guid.NewGuid(), new AuctionQueries.Viewer(null, 5, TimeSpan.FromDays(14), Now), CancellationToken.None);

        Assert.Null(page);
    }

    [Fact]
    public void NextBidder_IsTheHighestBidderWithoutADeal()
    {
        var winner = Guid.NewGuid();
        var second = Guid.NewGuid();
        var third = Guid.NewGuid();
        List<AuctionQueries.BidRow> bids =
        [
            new(third, "Third", 100m, Now),
            new(second, "Second", 150m, Now),
            new(third, "Third", 200m, Now),
            new(winner, "Winner", 300m, Now),
        ];

        var next = AuctionQueries.NextBidder(bids, [winner]);
        var afterThird = AuctionQueries.NextBidder(bids, [winner, third]);
        var none = AuctionQueries.NextBidder(bids, [winner, second, third]);

        Assert.Equal((third, "Third", 1, 200m), (next!.BidderId, next.DisplayName, next.Number, next.Price));
        Assert.Equal((second, 2, 150m), (afterThird!.BidderId, afterThird.Number, afterThird.Price));
        Assert.Null(none);
    }

    // ---------- helpers ----------

    private static Offer SeedPendingOffer(AppDbContext db, Guid bottleId, Guid buyerId, Guid sellerId)
    {
        var offer = new Offer { BottleId = bottleId, BuyerId = buyerId, SellerId = sellerId, OfferedPrice = 100m, Currency = "EUR" };
        db.Offers.Add(offer);
        db.SaveChanges();
        return offer;
    }

    /// <summary>A deal long ended, the buyer's 4 stars for the seller already shown.</summary>
    private static void SeedRatedOffer(AppDbContext db, Guid sellerId, Guid buyerId)
    {
        var bottle = SeedBottle(db, sellerId, name: "Sold long ago", isDeleted: true);
        var offer = new Offer
        {
            BottleId = bottle.Id,
            BuyerId = buyerId,
            SellerId = sellerId,
            OfferedPrice = 50m,
            Currency = "EUR",
            Status = OfferStatus.Accepted,
            CompletedAt = Now.AddDays(-60),
        };
        db.Offers.Add(offer);
        db.SaveChanges();
        db.DealRatings.Add(new DealRating { OfferId = offer.Id, RaterId = buyerId, RatedUserId = sellerId, RatedAs = DealRole.Seller, Stars = 4 });
        db.SaveChanges();
    }

    private static OfferService CreateOfferService(AppDbContext db, Guid userId) =>
        new(
            db,
            CurrentUser(userId),
            Mock.Of<INotificationService>(),
            Mock.Of<IBadgeService>(),
            Mock.Of<IWebHostEnvironment>(),
            NullLogger<OfferService>.Instance,
            Options.Create(new DealRatingOptions()));

    /// <summary>Saves the same watch on another connection just before this one's insert, as a parallel request would.</summary>
    private sealed class WatchFirstInterceptor : DbCommandInterceptor
    {
        public (Guid AuctionId, Guid UserId)? Watch { get; set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            await InsertFirstAsync(command, cancellationToken);
            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await InsertFirstAsync(command, cancellationToken);
            return result;
        }

        private async Task InsertFirstAsync(DbCommand command, CancellationToken cancellationToken)
        {
            if (Watch is not { } watch || !command.CommandText.Contains("INSERT INTO \"AuctionWatches\""))
                return;

            Watch = null;
            await using var other = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(command.Connection!).Options);
            other.AuctionWatches.Add(new AuctionWatch { AuctionId = watch.AuctionId, UserId = watch.UserId });
            await other.SaveChangesAsync(cancellationToken);
        }
    }
}
