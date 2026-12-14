using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Auctions;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Decorators;
using VirtualBar.Infrastructure.Persistence;
using static VirtualBar.Tests.Services.AuctionTestSupport;

namespace VirtualBar.Tests.Services;

/// <summary>
/// The guards of <see cref="AuctionValidationDecorator"/> (#215): each refusal with its status and reason, and that the
/// service behind it is called only once every guard passed.
/// </summary>
public sealed class AuctionValidationDecoratorTests
{
    private static readonly DateTime Now = Start.UtcDateTime;

    private readonly Mock<IAuctionService> inner = new();

    public AuctionValidationDecoratorTests()
    {
        var ok = Result<AuctionDetailDto>.Ok(new AuctionDetailDto());
        inner.Setup(s => s.StartAsync(It.IsAny<StartAuctionRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        inner.Setup(s => s.EditAsync(It.IsAny<Guid>(), It.IsAny<EditAuctionRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        inner.Setup(s => s.CancelAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        inner.Setup(s => s.AdminCancelAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        inner.Setup(s => s.PlaceBidAsync(It.IsAny<Guid>(), It.IsAny<PlaceBidRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        inner.Setup(s => s.GetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        inner.Setup(s => s.WatchAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<bool>.Ok(true));
        inner.Setup(s => s.UnwatchAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<bool>.Ok(true));
        inner.Setup(s => s.ListActiveAsync(It.IsAny<AuctionListQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PagedResult<AuctionCardDto>>.Ok(new PagedResult<AuctionCardDto>()));
        inner.Setup(s => s.ListSellingAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Result<List<AuctionCardDto>>.Ok([]));
        inner.Setup(s => s.ListBiddingAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Result<List<AuctionCardDto>>.Ok([]));
    }

    private static AppDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private AuctionValidationDecorator CreateDecorator(AppDbContext db, Guid? userId, bool isAdmin = false, AuctionOptions? options = null) =>
        new(inner.Object, db, CurrentUser(userId, isAdmin), Options.Create(options ?? new AuctionOptions()), Clock());

    private static StartAuctionRequest ValidStart(params (Guid BottleId, int Quantity)[] items) => new()
    {
        Title = "The lot",
        Currency = "EUR",
        StartingPrice = 100m,
        Items = items.Select(i => new AuctionItemRequest { BottleId = i.BottleId, Quantity = i.Quantity }).ToList(),
        AcceptLegalNotice = true,
    };

    private static void AssertRefused<T>(Result<T> result, ErrorCode code, string? reason = null)
    {
        Assert.False(result.Success);
        Assert.Equal(code, result.ErrorCode);
        Assert.Equal(reason, result.Reason);
    }

    // ---------- StartAsync ----------

    [Fact]
    public async Task StartAsync_WhenEveryGuardPasses_CallsTheService()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, quantity: 3, reservedQuantity: 1, withPhoto: true);
        var request = ValidStart((bottle.Id, 2));

        var result = await CreateDecorator(db, seller.Id).StartAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        inner.Verify(s => s.StartAsync(request, CancellationToken.None), Times.Once);
    }

    public static TheoryData<string, Action<StartAuctionRequest>> InvalidStarts => new()
    {
        { "legal notice", r => r.AcceptLegalNotice = false },
        { "currency blank", r => r.Currency = " " },
        { "currency unsupported", r => r.Currency = "BGN" },
        { "starting price zero", r => r.StartingPrice = 0m },
        { "starting price over the max", r => r.StartingPrice = 1_000_000.01m },
        { "starting price in fractions of a cent", r => r.StartingPrice = 100.001m },
        { "increment zero", r => r.MinIncrement = 0m },
        { "increment over the max", r => r.MinIncrement = 1_000_001m },
        { "increment in fractions of a cent", r => r.MinIncrement = 1.005m },
        { "reserve below the start", r => r.ReservePrice = 99.99m },
        { "reserve over the max", r => r.ReservePrice = 1_000_001m },
        { "reserve in fractions of a cent", r => r.ReservePrice = 150.001m },
        { "duration not allowed", r => r.DurationDays = 2 },
        { "no items", r => r.Items = [] },
        { "items null", r => r.Items = null! },
        { "quantity zero", r => r.Items[0].Quantity = 0 },
        { "same bottle twice", r => r.Items.Add(new AuctionItemRequest { BottleId = r.Items[0].BottleId, Quantity = 1 }) },
        { "too many bottles", r => r.Items[0].Quantity = 51 },
        { "no title for two entries", r => { r.Items.Add(new AuctionItemRequest { BottleId = Guid.NewGuid(), Quantity = 1 }); r.Title = "  "; } },
        { "title too long", r => r.Title = new string('t', AuctionLimits.MaxTitleLength + 1) },
        { "description too long", r => r.Description = new string('d', AuctionLimits.MaxDescriptionLength + 1) },
    };

    [Theory]
    [MemberData(nameof(InvalidStarts))]
    public async Task StartAsync_WhenTheRequestIsInvalid_Answers400(string because, Action<StartAuctionRequest> change)
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, quantity: 99);
        var request = ValidStart((bottle.Id, 1));
        change(request);

        var result = await CreateDecorator(db, seller.Id).StartAsync(request, CancellationToken.None);

        Assert.True(result.ErrorCode == ErrorCode.Validation, because);
        inner.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task StartAsync_AtEveryLimit_CallsTheService()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var first = SeedBottle(db, seller.Id, quantity: 49, withPhoto: true);
        var second = SeedBottle(db, seller.Id, withPhoto: true);
        var request = ValidStart((first.Id, 49), (second.Id, 1));
        request.StartingPrice = 1_000_000m;
        request.MinIncrement = 1_000_000m;
        request.ReservePrice = 1_000_000m;
        request.DurationDays = 14;
        request.Title = new string('t', AuctionLimits.MaxTitleLength);
        request.Description = new string('d', AuctionLimits.MaxDescriptionLength);

        var result = await CreateDecorator(db, seller.Id).StartAsync(request, CancellationToken.None);

        Assert.True(result.Success);
    }

    [Fact]
    public async Task StartAsync_WithoutATitleForOneEntryAndADefaultDuration_CallsTheService()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, quantity: 2, withPhoto: true);
        var request = ValidStart((bottle.Id, 2));
        request.Title = null;
        request.Description = null;
        request.DurationDays = null;

        var result = await CreateDecorator(db, seller.Id).StartAsync(request, CancellationToken.None);

        Assert.True(result.Success);
    }

    [Fact]
    public async Task StartAsync_WhenABottleIsMissingOrDeleted_Answers404()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var live = SeedBottle(db, seller.Id);
        var deleted = SeedBottle(db, seller.Id, isDeleted: true);

        var missing = await CreateDecorator(db, seller.Id).StartAsync(ValidStart((live.Id, 1), (Guid.NewGuid(), 1)), CancellationToken.None);
        var gone = await CreateDecorator(db, seller.Id).StartAsync(ValidStart((deleted.Id, 1)), CancellationToken.None);

        AssertRefused(missing, ErrorCode.NotFound);
        AssertRefused(gone, ErrorCode.NotFound);
        inner.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task StartAsync_WhenABottleIsSomeoneElses_Answers403()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var other = SeedUser(db, "Other");
        var mine = SeedBottle(db, seller.Id);
        var theirs = SeedBottle(db, other.Id);

        var result = await CreateDecorator(db, seller.Id).StartAsync(ValidStart((mine.Id, 1), (theirs.Id, 1)), CancellationToken.None);

        AssertRefused(result, ErrorCode.Forbidden);
        inner.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task StartAsync_WhenTooFewBottlesAreFree_Answers409NoBottleLeft()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, quantity: 3, reservedQuantity: 2);

        var result = await CreateDecorator(db, seller.Id).StartAsync(ValidStart((bottle.Id, 2)), CancellationToken.None);

        AssertRefused(result, ErrorCode.Conflict, AuctionErrorReasons.NoBottleLeft);
        inner.VerifyNoOtherCalls();
    }

    /// <summary>A sale shows the bottle (#237): every bottle of the lot needs a live photo, a deleted one does not count.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartAsync_WhenABottleOfTheLotHasNoPhoto_Answers409PhotoRequired(bool withDeletedPhoto)
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var pictured = SeedBottle(db, seller.Id, withPhoto: true);
        var bare = SeedBottle(db, seller.Id, name: "Ardbeg 10");
        if (withDeletedPhoto)
        {
            db.BottleImages.Add(new BottleImage
            {
                BottleId = bare.Id, Url = "/uploads/bottles/gone.jpg", IsPrimary = true,
                IsDeleted = true, DeletedAt = DateTime.UtcNow,
            });
            db.SaveChanges();
        }

        var result = await CreateDecorator(db, seller.Id).StartAsync(ValidStart((pictured.Id, 1), (bare.Id, 1)), CancellationToken.None);

        AssertRefused(result, ErrorCode.Conflict, AuctionErrorReasons.PhotoRequired);
        Assert.Equal(AuctionValidationDecorator.PhotoRequiredMessage, result.Error);
        inner.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task StartAsync_WhenTheSellerRunsTheMostAuctions_Answers409TooManyRunning()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, quantity: 5, withPhoto: true);
        SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold);
        SeedAuction(db, seller.Id, [(bottle.Id, 1)], isDeleted: true);
        var options = new AuctionOptions { MaxRunningPerSeller = 2 };

        var atTheLimit = await CreateDecorator(db, seller.Id, options: options).StartAsync(ValidStart((bottle.Id, 1)), CancellationToken.None);
        var belowIt = await CreateDecorator(db, seller.Id, options: new AuctionOptions { MaxRunningPerSeller = 3 })
            .StartAsync(ValidStart((bottle.Id, 1)), CancellationToken.None);

        AssertRefused(atTheLimit, ErrorCode.Conflict, AuctionErrorReasons.TooManyRunning);
        Assert.True(belowIt.Success);
    }

    // ---------- EditAsync ----------

    private static EditAuctionRequest ValidEdit() => new() { Title = "New title", StartingPrice = 120m };

    [Fact]
    public async Task EditAsync_WhenEveryGuardPasses_CallsTheService()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        var request = new EditAuctionRequest { Title = null, StartingPrice = 120m };

        var result = await CreateDecorator(db, seller.Id).EditAsync(auction.Id, request, CancellationToken.None);

        Assert.True(result.Success);
        inner.Verify(s => s.EditAsync(auction.Id, request, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task EditAsync_WhenTheAuctionIsMissingOrDeleted_Answers404()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var deleted = SeedAuction(db, seller.Id, [(bottle.Id, 1)], isDeleted: true);

        AssertRefused(await CreateDecorator(db, seller.Id).EditAsync(Guid.NewGuid(), ValidEdit(), CancellationToken.None), ErrorCode.NotFound);
        AssertRefused(await CreateDecorator(db, seller.Id).EditAsync(deleted.Id, ValidEdit(), CancellationToken.None), ErrorCode.NotFound);
        inner.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task EditAsync_BySomeoneElse_Answers403()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var other = SeedUser(db, "Other");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);

        AssertRefused(await CreateDecorator(db, other.Id).EditAsync(auction.Id, ValidEdit(), CancellationToken.None), ErrorCode.Forbidden);
        inner.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(AuctionStatus.Cancelled, 1, 0, AuctionErrorReasons.AuctionEnded)]
    [InlineData(AuctionStatus.Active, -1, 0, AuctionErrorReasons.AuctionEnded)]
    [InlineData(AuctionStatus.Active, 1, 1, AuctionErrorReasons.HasBids)]
    public async Task EditAsync_WhenNotRunningWithoutBids_Answers409(AuctionStatus status, int endsInMinutes, int bids, string reason)
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: status, endsAt: Now.AddMinutes(endsInMinutes), bidsCount: bids);

        AssertRefused(await CreateDecorator(db, seller.Id).EditAsync(auction.Id, ValidEdit(), CancellationToken.None), ErrorCode.Conflict, reason);
        inner.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task EditAsync_WhenAPriceIsInvalid_Answers400()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);

        var result = await CreateDecorator(db, seller.Id).EditAsync(
            auction.Id, new EditAuctionRequest { Title = "x", StartingPrice = -1m }, CancellationToken.None);

        AssertRefused(result, ErrorCode.Validation);
        inner.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task EditAsync_WithoutATitleForALotOfTwoEntries_Answers400()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var first = SeedBottle(db, seller.Id);
        var second = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(first.Id, 1), (second.Id, 1)]);

        var result = await CreateDecorator(db, seller.Id).EditAsync(
            auction.Id, new EditAuctionRequest { Title = null, StartingPrice = 100m }, CancellationToken.None);

        AssertRefused(result, ErrorCode.Validation);
        inner.VerifyNoOtherCalls();
    }

    // ---------- CancelAsync ----------

    [Fact]
    public async Task CancelAsync_WhenEveryGuardPasses_CallsTheService()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);

        Assert.True((await CreateDecorator(db, seller.Id).CancelAsync(auction.Id, CancellationToken.None)).Success);
        inner.Verify(s => s.CancelAsync(auction.Id, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task CancelAsync_RefusesAMissingAuctionSomeoneElseAndAnAuctionWithABid()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var other = SeedUser(db, "Other");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        var withBid = SeedAuction(db, seller.Id, [(bottle.Id, 1)], bidsCount: 1);

        AssertRefused(await CreateDecorator(db, seller.Id).CancelAsync(Guid.NewGuid(), CancellationToken.None), ErrorCode.NotFound);
        AssertRefused(await CreateDecorator(db, other.Id).CancelAsync(auction.Id, CancellationToken.None), ErrorCode.Forbidden);
        AssertRefused(await CreateDecorator(db, seller.Id).CancelAsync(withBid.Id, CancellationToken.None), ErrorCode.Conflict, AuctionErrorReasons.HasBids);
        inner.VerifyNoOtherCalls();
    }

    // ---------- AdminCancelAsync ----------

    [Fact]
    public async Task AdminCancelAsync_ByAnAdmin_CallsTheServiceEvenWithBids()
    {
        await using var db = CreateDbContext();
        var admin = SeedUser(db, "Admin");
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], bidsCount: 3, endsAt: Now.AddMinutes(-1));

        Assert.True((await CreateDecorator(db, admin.Id, isAdmin: true).AdminCancelAsync(auction.Id, CancellationToken.None)).Success);
        inner.Verify(s => s.AdminCancelAsync(auction.Id, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task AdminCancelAsync_RefusesACollectorAMissingAuctionAndAClosedOne()
    {
        await using var db = CreateDbContext();
        var admin = SeedUser(db, "Admin");
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        var sold = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Sold);

        AssertRefused(await CreateDecorator(db, seller.Id).AdminCancelAsync(auction.Id, CancellationToken.None), ErrorCode.Forbidden);
        AssertRefused(await CreateDecorator(db, admin.Id, isAdmin: true).AdminCancelAsync(Guid.NewGuid(), CancellationToken.None), ErrorCode.NotFound);
        AssertRefused(await CreateDecorator(db, admin.Id, isAdmin: true).AdminCancelAsync(sold.Id, CancellationToken.None),
            ErrorCode.Conflict, AuctionErrorReasons.AuctionEnded);
        inner.VerifyNoOtherCalls();
    }

    // ---------- PlaceBidAsync ----------

    [Fact]
    public async Task PlaceBidAsync_AtTheMinimum_CallsTheService()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], currentPrice: 210m, bidsCount: 1);
        var request = new PlaceBidRequest { Amount = 221m };

        Assert.True((await CreateDecorator(db, bidder.Id).PlaceBidAsync(auction.Id, request, CancellationToken.None)).Success);
        inner.Verify(s => s.PlaceBidAsync(auction.Id, request, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task PlaceBidAsync_WhenBelowTheStartingPriceWithoutABid_Answers400BidTooLow()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id);
        var fresh = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);

        var result = await CreateDecorator(db, bidder.Id).PlaceBidAsync(fresh.Id, new PlaceBidRequest { Amount = 99m }, CancellationToken.None);

        AssertRefused(result, ErrorCode.Validation, AuctionErrorReasons.BidTooLow);
        Assert.Contains("100", result.Error);
        inner.VerifyNoOtherCalls();
    }

    /// <summary>
    /// A bid below the minimum once the auction has a bid comes from a page another bid made stale, so it is refused as
    /// the database refuses a bid that lost the race: a 409, which the endpoint sends with the auction as it now stands
    /// and the page shows as "someone outbid you" (#234).
    /// </summary>
    [Fact]
    public async Task PlaceBidAsync_WhenBelowTheMinimumAfterABid_Answers409BidTooLow()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id);
        var withBid = SeedAuction(db, seller.Id, [(bottle.Id, 1)], currentPrice: 200m, bidsCount: 1, minIncrement: 10m);

        var stale = await CreateDecorator(db, bidder.Id).PlaceBidAsync(withBid.Id, new PlaceBidRequest { Amount = 200m }, CancellationToken.None);
        var belowIncrement = await CreateDecorator(db, bidder.Id).PlaceBidAsync(withBid.Id, new PlaceBidRequest { Amount = 209.99m }, CancellationToken.None);

        AssertRefused(stale, ErrorCode.Conflict, AuctionErrorReasons.BidTooLow);
        AssertRefused(belowIncrement, ErrorCode.Conflict, AuctionErrorReasons.BidTooLow);
        Assert.Contains("210", belowIncrement.Error);
        inner.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(1_000_000.01)]
    [InlineData(150.005)]
    public async Task PlaceBidAsync_OverTheMaxOrInFractionsOfACent_Answers400(decimal amount)
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);

        var result = await CreateDecorator(db, bidder.Id).PlaceBidAsync(auction.Id, new PlaceBidRequest { Amount = amount }, CancellationToken.None);

        AssertRefused(result, ErrorCode.Validation);
        inner.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PlaceBidAsync_RefusesAMissingAuctionTheSellerAndAnEndedAuction()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bidder = SeedUser(db, "Bidder");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        var pastItsEnd = SeedAuction(db, seller.Id, [(bottle.Id, 1)], endsAt: Now);
        var cancelled = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Cancelled);
        var bid = new PlaceBidRequest { Amount = 500m };

        AssertRefused(await CreateDecorator(db, bidder.Id).PlaceBidAsync(Guid.NewGuid(), bid, CancellationToken.None), ErrorCode.NotFound);
        AssertRefused(await CreateDecorator(db, seller.Id).PlaceBidAsync(auction.Id, bid, CancellationToken.None), ErrorCode.Forbidden);
        AssertRefused(await CreateDecorator(db, bidder.Id).PlaceBidAsync(pastItsEnd.Id, bid, CancellationToken.None), ErrorCode.Conflict, AuctionErrorReasons.AuctionEnded);
        AssertRefused(await CreateDecorator(db, bidder.Id).PlaceBidAsync(cancelled.Id, bid, CancellationToken.None), ErrorCode.Conflict, AuctionErrorReasons.AuctionEnded);
        inner.VerifyNoOtherCalls();
    }

    // ---------- WatchAsync / UnwatchAsync ----------

    [Fact]
    public async Task WatchAndUnwatch_ByACollector_CallTheService()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var watcher = SeedUser(db, "Watcher");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);
        var decorator = CreateDecorator(db, watcher.Id);

        Assert.True((await decorator.WatchAsync(auction.Id, CancellationToken.None)).Success);
        Assert.True((await decorator.UnwatchAsync(auction.Id, CancellationToken.None)).Success);
        inner.Verify(s => s.WatchAsync(auction.Id, CancellationToken.None), Times.Once);
        inner.Verify(s => s.UnwatchAsync(auction.Id, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task WatchAndUnwatch_RefuseAMissingAuctionAndTheSeller()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var watcher = SeedUser(db, "Watcher");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)]);

        AssertRefused(await CreateDecorator(db, watcher.Id).WatchAsync(Guid.NewGuid(), CancellationToken.None), ErrorCode.NotFound);
        AssertRefused(await CreateDecorator(db, seller.Id).WatchAsync(auction.Id, CancellationToken.None), ErrorCode.Forbidden);
        AssertRefused(await CreateDecorator(db, watcher.Id).UnwatchAsync(Guid.NewGuid(), CancellationToken.None), ErrorCode.NotFound);
        AssertRefused(await CreateDecorator(db, seller.Id).UnwatchAsync(auction.Id, CancellationToken.None), ErrorCode.Forbidden);
        inner.VerifyNoOtherCalls();
    }

    // ---------- Reads ----------

    [Fact]
    public async Task GetAsync_ReadsALiveAuctionAndRefusesAMissingOne()
    {
        await using var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], status: AuctionStatus.Cancelled);
        var deleted = SeedAuction(db, seller.Id, [(bottle.Id, 1)], isDeleted: true);

        Assert.True((await CreateDecorator(db, null).GetAsync(auction.Id, CancellationToken.None)).Success);
        AssertRefused(await CreateDecorator(db, null).GetAsync(deleted.Id, CancellationToken.None), ErrorCode.NotFound);
        inner.Verify(s => s.GetAsync(auction.Id, CancellationToken.None), Times.Once);
        inner.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(0, 0, 1, AuctionListQuery.DefaultPageSize)]
    [InlineData(-3, -1, 1, AuctionListQuery.DefaultPageSize)]
    [InlineData(2, 100, 2, AuctionListQuery.MaxPageSize)]
    [InlineData(1000, 10, 1000, 10)]
    public async Task ListActiveAsync_ClampsThePage(int page, int pageSize, int expectedPage, int expectedSize)
    {
        await using var db = CreateDbContext();

        var result = await CreateDecorator(db, null).ListActiveAsync(
            new AuctionListQuery { Category = SpiritCategory.Rum, Page = page, PageSize = pageSize }, CancellationToken.None);

        Assert.True(result.Success);
        inner.Verify(s => s.ListActiveAsync(
            It.Is<AuctionListQuery>(q => q.Page == expectedPage && q.PageSize == expectedSize && q.Category == SpiritCategory.Rum),
            CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task ListActiveAsync_RefusesAnUnknownCategoryAndADeepPage()
    {
        await using var db = CreateDbContext();

        AssertRefused(await CreateDecorator(db, null).ListActiveAsync(
            new AuctionListQuery { Category = (SpiritCategory)99 }, CancellationToken.None), ErrorCode.Validation);
        AssertRefused(await CreateDecorator(db, null).ListActiveAsync(
            new AuctionListQuery { Page = AuctionListQuery.MaxPage + 1 }, CancellationToken.None), ErrorCode.Validation);
        inner.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ListSellingAndBidding_CallTheService()
    {
        await using var db = CreateDbContext();
        var decorator = CreateDecorator(db, Guid.NewGuid());

        Assert.True((await decorator.ListSellingAsync(CancellationToken.None)).Success);
        Assert.True((await decorator.ListBiddingAsync(CancellationToken.None)).Success);
        inner.Verify(s => s.ListSellingAsync(CancellationToken.None), Times.Once);
        inner.Verify(s => s.ListBiddingAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task EveryMethod_WhenCancelled_ThrowsBeforeTheService()
    {
        await using var db = CreateDbContext();
        var decorator = CreateDecorator(db, Guid.NewGuid(), isAdmin: true);
        using var source = new CancellationTokenSource();
        source.Cancel();
        var token = source.Token;
        var id = Guid.NewGuid();

        await Assert.ThrowsAsync<OperationCanceledException>(() => decorator.StartAsync(ValidStart(), token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => decorator.EditAsync(id, ValidEdit(), token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => decorator.CancelAsync(id, token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => decorator.AdminCancelAsync(id, token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => decorator.PlaceBidAsync(id, new PlaceBidRequest(), token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => decorator.WatchAsync(id, token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => decorator.UnwatchAsync(id, token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => decorator.GetAsync(id, token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => decorator.ListActiveAsync(new AuctionListQuery(), token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => decorator.ListSellingAsync(token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => decorator.ListBiddingAsync(token));
        inner.VerifyNoOtherCalls();
    }
}
