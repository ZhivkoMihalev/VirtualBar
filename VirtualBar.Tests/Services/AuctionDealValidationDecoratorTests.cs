using Microsoft.EntityFrameworkCore;
using Moq;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Auctions;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Decorators;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;
using static VirtualBar.Tests.Services.AuctionTestSupport;

namespace VirtualBar.Tests.Services;

/// <summary>
/// The guards of <see cref="AuctionDealValidationDecorator"/> (#215): each refusal with its status, and that the service
/// behind it is called only once every guard passed.
/// </summary>
public sealed class AuctionDealValidationDecoratorTests
{
    private static readonly DateTime Now = Start.UtcDateTime;

    private readonly Mock<IAuctionDealService> inner = new();

    public AuctionDealValidationDecoratorTests()
    {
        var ok = Result<AuctionDetailDto>.Ok(new AuctionDetailDto());
        inner.Setup(s => s.ConfirmReceiptAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        inner.Setup(s => s.CancelAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        inner.Setup(s => s.OfferNextAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        inner.Setup(s => s.ReleaseAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        inner.Setup(s => s.AcceptOfferAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        inner.Setup(s => s.DeclineOfferAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        inner.Setup(s => s.AddToBarAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        inner.Setup(s => s.SkipAddToBarAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
    }

    private static AppDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private AuctionDealValidationDecorator CreateDecorator(AppDbContext db, Guid userId) =>
        new(inner.Object, db, CurrentUser(userId), Clock());

    private static void AssertRefused<T>(Result<T> result, ErrorCode code, string error)
    {
        Assert.False(result.Success);
        Assert.Equal(code, result.ErrorCode);
        Assert.Equal(error, result.Error);
    }

    /// <summary>A seller, a buyer, a stranger and a sold auction with one deal of the buyer's.</summary>
    private static (AppUser Seller, AppUser Buyer, AppUser Stranger, Auction Auction, AuctionDeal Deal) SeedDeal(
        AppDbContext db,
        AuctionDealStatus status,
        OfferBarChoice barChoice = OfferBarChoice.Added,
        DateTime? answerDueAt = null,
        bool cancelledByBuyer = false,
        DateTime? sellerDecidedAt = null)
    {
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var stranger = SeedUser(db, "Stranger");
        var auction = SeedAuction(db, seller.Id, [], status: AuctionStatus.Sold);
        SeedBid(db, auction.Id, buyer.Id, 150m);
        var deal = AuctionTestSupport.SeedDeal(db, auction.Id, buyer.Id, 150m, status, barChoice: barChoice, answerDueAt: answerDueAt,
            cancelledByBuyer: cancelledByBuyer, sellerDecisionDueAt: Now.AddHours(1), sellerDecidedAt: sellerDecidedAt);
        return (seller, buyer, stranger, auction, deal);
    }

    // ---------- ConfirmReceiptAsync ----------

    [Fact]
    public async Task ConfirmReceiptAsync_WhenTheBuyerConfirmsADealAwaitingReceipt_CallsTheService()
    {
        await using var db = CreateDbContext();
        var (_, buyer, _, _, deal) = SeedDeal(db, AuctionDealStatus.AwaitingReceipt);

        var result = await CreateDecorator(db, buyer.Id).ConfirmReceiptAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        inner.Verify(s => s.ConfirmReceiptAsync(deal.Id, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task ConfirmReceiptAsync_WhenTheDealIsMissingOrDeleted_ReturnsNotFound()
    {
        await using var db = CreateDbContext();
        var (_, buyer, _, _, deal) = SeedDeal(db, AuctionDealStatus.AwaitingReceipt);
        deal.IsDeleted = true;
        await db.SaveChangesAsync();
        var decorator = CreateDecorator(db, buyer.Id);

        AssertRefused(await decorator.ConfirmReceiptAsync(Guid.NewGuid(), CancellationToken.None), ErrorCode.NotFound, AuctionDealValidationDecorator.DealNotFoundMessage);
        AssertRefused(await decorator.ConfirmReceiptAsync(deal.Id, CancellationToken.None), ErrorCode.NotFound, AuctionDealValidationDecorator.DealNotFoundMessage);
        Assert.Empty(inner.Invocations);
    }

    [Fact]
    public async Task ConfirmReceiptAsync_WhenTheSellerConfirms_ReturnsForbidden()
    {
        await using var db = CreateDbContext();
        var (seller, _, _, _, deal) = SeedDeal(db, AuctionDealStatus.AwaitingReceipt);

        var result = await CreateDecorator(db, seller.Id).ConfirmReceiptAsync(deal.Id, CancellationToken.None);

        AssertRefused(result, ErrorCode.Forbidden, AuctionDealValidationDecorator.BuyerOnlyMessage);
        Assert.Empty(inner.Invocations);
    }

    [Fact]
    public async Task ConfirmReceiptAsync_WhenTheDealDoesNotAwaitReceipt_ReturnsConflict()
    {
        await using var db = CreateDbContext();
        var (_, buyer, _, _, deal) = SeedDeal(db, AuctionDealStatus.Completed);

        var result = await CreateDecorator(db, buyer.Id).ConfirmReceiptAsync(deal.Id, CancellationToken.None);

        AssertRefused(result, ErrorCode.Conflict, AuctionDealService.NotAwaitingReceiptMessage);
        Assert.Empty(inner.Invocations);
    }

    // ---------- CancelAsync ----------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelAsync_WhenTheBuyerOrTheSellerCancelsADealAwaitingReceipt_CallsTheService(bool byBuyer)
    {
        await using var db = CreateDbContext();
        var (seller, buyer, _, _, deal) = SeedDeal(db, AuctionDealStatus.AwaitingReceipt);

        var result = await CreateDecorator(db, byBuyer ? buyer.Id : seller.Id).CancelAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        inner.Verify(s => s.CancelAsync(deal.Id, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task CancelAsync_WhenTheDealIsMissing_ReturnsNotFound()
    {
        await using var db = CreateDbContext();
        var (_, buyer, _, _, _) = SeedDeal(db, AuctionDealStatus.AwaitingReceipt);

        var result = await CreateDecorator(db, buyer.Id).CancelAsync(Guid.NewGuid(), CancellationToken.None);

        AssertRefused(result, ErrorCode.NotFound, AuctionDealValidationDecorator.DealNotFoundMessage);
    }

    [Fact]
    public async Task CancelAsync_WhenSomeoneElseCancels_ReturnsForbidden()
    {
        await using var db = CreateDbContext();
        var (_, _, stranger, _, deal) = SeedDeal(db, AuctionDealStatus.AwaitingReceipt);

        var result = await CreateDecorator(db, stranger.Id).CancelAsync(deal.Id, CancellationToken.None);

        AssertRefused(result, ErrorCode.Forbidden, AuctionDealValidationDecorator.PartiesOnlyMessage);
        Assert.Empty(inner.Invocations);
    }

    [Fact]
    public async Task CancelAsync_WhenTheDealDoesNotAwaitReceipt_ReturnsConflict()
    {
        await using var db = CreateDbContext();
        var (seller, _, _, _, deal) = SeedDeal(db, AuctionDealStatus.Completed);

        var result = await CreateDecorator(db, seller.Id).CancelAsync(deal.Id, CancellationToken.None);

        AssertRefused(result, ErrorCode.Conflict, AuctionDealService.NotAwaitingReceiptMessage);
    }

    // ---------- OfferNextAsync and ReleaseAsync ----------

    [Fact]
    public async Task OfferNextAsync_WhenADecisionIsPendingAndABidderIsLeft_CallsTheService()
    {
        await using var db = CreateDbContext();
        var (seller, _, stranger, auction, _) = SeedDeal(db, AuctionDealStatus.Declined);
        SeedBid(db, auction.Id, stranger.Id, 120m);

        var result = await CreateDecorator(db, seller.Id).OfferNextAsync(auction.Id, CancellationToken.None);

        Assert.True(result.Success);
        inner.Verify(s => s.OfferNextAsync(auction.Id, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task OfferNextAsync_WhenNoBidderIsLeft_ReturnsConflict()
    {
        await using var db = CreateDbContext();
        var (seller, _, _, auction, _) = SeedDeal(db, AuctionDealStatus.Cancelled, cancelledByBuyer: true);

        var result = await CreateDecorator(db, seller.Id).OfferNextAsync(auction.Id, CancellationToken.None);

        AssertRefused(result, ErrorCode.Conflict, AuctionDealService.NoNextBidderMessage);
        Assert.Empty(inner.Invocations);
    }

    [Fact]
    public async Task OfferNextAsync_WhenTheAuctionIsMissingOrDeleted_ReturnsNotFound()
    {
        await using var db = CreateDbContext();
        var (seller, _, _, auction, _) = SeedDeal(db, AuctionDealStatus.Declined);
        auction.IsDeleted = true;
        await db.SaveChangesAsync();
        var decorator = CreateDecorator(db, seller.Id);

        AssertRefused(await decorator.OfferNextAsync(Guid.NewGuid(), CancellationToken.None), ErrorCode.NotFound, AuctionValidationDecorator.NotFoundMessage);
        AssertRefused(await decorator.OfferNextAsync(auction.Id, CancellationToken.None), ErrorCode.NotFound, AuctionValidationDecorator.NotFoundMessage);
    }

    [Fact]
    public async Task OfferNextAsync_WhenSomeoneElseDecides_ReturnsForbidden()
    {
        await using var db = CreateDbContext();
        var (_, buyer, _, auction, _) = SeedDeal(db, AuctionDealStatus.Declined);

        var result = await CreateDecorator(db, buyer.Id).OfferNextAsync(auction.Id, CancellationToken.None);

        AssertRefused(result, ErrorCode.Forbidden, AuctionValidationDecorator.SellerOnlyMessage);
    }

    [Theory]
    [InlineData(AuctionDealStatus.AwaitingReceipt, false, false)]
    [InlineData(AuctionDealStatus.Cancelled, false, false)]
    [InlineData(AuctionDealStatus.Expired, false, true)]
    public async Task OfferNextAsync_WhenNoDecisionIsPending_ReturnsConflict(AuctionDealStatus status, bool cancelledByBuyer, bool decided)
    {
        await using var db = CreateDbContext();
        var (seller, _, stranger, auction, _) = SeedDeal(db, status, cancelledByBuyer: cancelledByBuyer, sellerDecidedAt: decided ? Now : null);
        SeedBid(db, auction.Id, stranger.Id, 120m);

        var result = await CreateDecorator(db, seller.Id).OfferNextAsync(auction.Id, CancellationToken.None);

        AssertRefused(result, ErrorCode.Conflict, AuctionDealService.NoDecisionPendingMessage);
    }

    [Fact]
    public async Task ReleaseAsync_WhenADecisionIsPending_CallsTheService()
    {
        await using var db = CreateDbContext();
        var (seller, _, _, auction, _) = SeedDeal(db, AuctionDealStatus.Cancelled, cancelledByBuyer: true);

        var result = await CreateDecorator(db, seller.Id).ReleaseAsync(auction.Id, CancellationToken.None);

        Assert.True(result.Success);
        inner.Verify(s => s.ReleaseAsync(auction.Id, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task ReleaseAsync_WhenRefused_DoesNotCallTheService()
    {
        await using var db = CreateDbContext();
        var (seller, buyer, _, auction, _) = SeedDeal(db, AuctionDealStatus.AwaitingReceipt);

        AssertRefused(await CreateDecorator(db, seller.Id).ReleaseAsync(Guid.NewGuid(), CancellationToken.None), ErrorCode.NotFound, AuctionValidationDecorator.NotFoundMessage);
        AssertRefused(await CreateDecorator(db, buyer.Id).ReleaseAsync(auction.Id, CancellationToken.None), ErrorCode.Forbidden, AuctionValidationDecorator.SellerOnlyMessage);
        AssertRefused(await CreateDecorator(db, seller.Id).ReleaseAsync(auction.Id, CancellationToken.None), ErrorCode.Conflict, AuctionDealService.NoDecisionPendingMessage);
        Assert.Empty(inner.Invocations);
    }

    // ---------- AcceptOfferAsync and DeclineOfferAsync ----------

    [Fact]
    public async Task AcceptOfferAsync_WhenTheBidderAcceptsAnOpenOffer_CallsTheService()
    {
        await using var db = CreateDbContext();
        var (_, buyer, _, _, deal) = SeedDeal(db, AuctionDealStatus.Offered, answerDueAt: Now.AddSeconds(1));

        var result = await CreateDecorator(db, buyer.Id).AcceptOfferAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        inner.Verify(s => s.AcceptOfferAsync(deal.Id, CancellationToken.None), Times.Once);
    }

    [Theory]
    [InlineData(AuctionDealStatus.Offered, 0)]
    [InlineData(AuctionDealStatus.Declined, 60)]
    public async Task AcceptOfferAsync_WhenTheOfferIsNotOpen_ReturnsConflict(AuctionDealStatus status, int minutesLeft)
    {
        await using var db = CreateDbContext();
        var (_, buyer, _, _, deal) = SeedDeal(db, status, answerDueAt: Now.AddMinutes(minutesLeft));

        var result = await CreateDecorator(db, buyer.Id).AcceptOfferAsync(deal.Id, CancellationToken.None);

        AssertRefused(result, ErrorCode.Conflict, AuctionDealService.NotOfferedMessage);
        Assert.Empty(inner.Invocations);
    }

    [Fact]
    public async Task AcceptOfferAsync_WhenRefusedForTheDeal_DoesNotCallTheService()
    {
        await using var db = CreateDbContext();
        var (seller, _, _, _, deal) = SeedDeal(db, AuctionDealStatus.Offered, answerDueAt: Now.AddHours(1));

        AssertRefused(await CreateDecorator(db, seller.Id).AcceptOfferAsync(Guid.NewGuid(), CancellationToken.None), ErrorCode.NotFound, AuctionDealValidationDecorator.DealNotFoundMessage);
        AssertRefused(await CreateDecorator(db, seller.Id).AcceptOfferAsync(deal.Id, CancellationToken.None), ErrorCode.Forbidden, AuctionDealValidationDecorator.BuyerOnlyMessage);
        Assert.Empty(inner.Invocations);
    }

    [Fact]
    public async Task DeclineOfferAsync_WhenTheBidderDeclinesAnOffer_CallsTheService()
    {
        await using var db = CreateDbContext();
        var (_, buyer, _, _, deal) = SeedDeal(db, AuctionDealStatus.Offered, answerDueAt: Now.AddHours(1));

        var result = await CreateDecorator(db, buyer.Id).DeclineOfferAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        inner.Verify(s => s.DeclineOfferAsync(deal.Id, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task DeclineOfferAsync_WhenRefused_DoesNotCallTheService()
    {
        await using var db = CreateDbContext();
        var (seller, buyer, _, _, deal) = SeedDeal(db, AuctionDealStatus.AwaitingReceipt);

        AssertRefused(await CreateDecorator(db, buyer.Id).DeclineOfferAsync(Guid.NewGuid(), CancellationToken.None), ErrorCode.NotFound, AuctionDealValidationDecorator.DealNotFoundMessage);
        AssertRefused(await CreateDecorator(db, seller.Id).DeclineOfferAsync(deal.Id, CancellationToken.None), ErrorCode.Forbidden, AuctionDealValidationDecorator.BuyerOnlyMessage);
        AssertRefused(await CreateDecorator(db, buyer.Id).DeclineOfferAsync(deal.Id, CancellationToken.None), ErrorCode.Conflict, AuctionDealService.NotOfferedMessage);
        Assert.Empty(inner.Invocations);
    }

    // ---------- AddToBarAsync and SkipAddToBarAsync ----------

    [Theory]
    [InlineData(OfferBarChoice.Pending)]
    [InlineData(OfferBarChoice.Skipped)]
    public async Task AddToBarAsync_WhenTheBuyerAddsACompletedLotNotYetAdded_CallsTheService(OfferBarChoice barChoice)
    {
        await using var db = CreateDbContext();
        var (_, buyer, _, _, deal) = SeedDeal(db, AuctionDealStatus.Completed, barChoice);

        var result = await CreateDecorator(db, buyer.Id).AddToBarAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        inner.Verify(s => s.AddToBarAsync(deal.Id, CancellationToken.None), Times.Once);
    }

    [Theory]
    [InlineData(AuctionDealStatus.Completed, OfferBarChoice.Added)]
    [InlineData(AuctionDealStatus.AwaitingReceipt, OfferBarChoice.Pending)]
    public async Task AddToBarAsync_WhenTheLotDoesNotWaitToBeAdded_ReturnsConflict(AuctionDealStatus status, OfferBarChoice barChoice)
    {
        await using var db = CreateDbContext();
        var (_, buyer, _, _, deal) = SeedDeal(db, status, barChoice);

        var result = await CreateDecorator(db, buyer.Id).AddToBarAsync(deal.Id, CancellationToken.None);

        AssertRefused(result, ErrorCode.Conflict, AuctionDealService.NotAwaitingBarChoiceMessage);
        Assert.Empty(inner.Invocations);
    }

    [Fact]
    public async Task AddToBarAsync_WhenRefusedForTheDeal_DoesNotCallTheService()
    {
        await using var db = CreateDbContext();
        var (seller, _, _, _, deal) = SeedDeal(db, AuctionDealStatus.Completed, OfferBarChoice.Pending);

        AssertRefused(await CreateDecorator(db, seller.Id).AddToBarAsync(Guid.NewGuid(), CancellationToken.None), ErrorCode.NotFound, AuctionDealValidationDecorator.DealNotFoundMessage);
        AssertRefused(await CreateDecorator(db, seller.Id).AddToBarAsync(deal.Id, CancellationToken.None), ErrorCode.Forbidden, AuctionDealValidationDecorator.BuyerOnlyMessage);
        Assert.Empty(inner.Invocations);
    }

    [Fact]
    public async Task SkipAddToBarAsync_WhenTheBuyerSkipsAPendingLot_CallsTheService()
    {
        await using var db = CreateDbContext();
        var (_, buyer, _, _, deal) = SeedDeal(db, AuctionDealStatus.Completed, OfferBarChoice.Pending);

        var result = await CreateDecorator(db, buyer.Id).SkipAddToBarAsync(deal.Id, CancellationToken.None);

        Assert.True(result.Success);
        inner.Verify(s => s.SkipAddToBarAsync(deal.Id, CancellationToken.None), Times.Once);
    }

    [Theory]
    [InlineData(AuctionDealStatus.Completed, OfferBarChoice.Skipped)]
    [InlineData(AuctionDealStatus.Cancelled, OfferBarChoice.Pending)]
    public async Task SkipAddToBarAsync_WhenTheLotDoesNotAwaitAnAnswer_ReturnsConflict(AuctionDealStatus status, OfferBarChoice barChoice)
    {
        await using var db = CreateDbContext();
        var (_, buyer, _, _, deal) = SeedDeal(db, status, barChoice);

        var result = await CreateDecorator(db, buyer.Id).SkipAddToBarAsync(deal.Id, CancellationToken.None);

        AssertRefused(result, ErrorCode.Conflict, AuctionDealService.NotAwaitingBarChoiceMessage);
    }

    [Fact]
    public async Task SkipAddToBarAsync_WhenRefusedForTheDeal_DoesNotCallTheService()
    {
        await using var db = CreateDbContext();
        var (seller, _, _, _, deal) = SeedDeal(db, AuctionDealStatus.Completed, OfferBarChoice.Pending);

        AssertRefused(await CreateDecorator(db, seller.Id).SkipAddToBarAsync(Guid.NewGuid(), CancellationToken.None), ErrorCode.NotFound, AuctionDealValidationDecorator.DealNotFoundMessage);
        AssertRefused(await CreateDecorator(db, seller.Id).SkipAddToBarAsync(deal.Id, CancellationToken.None), ErrorCode.Forbidden, AuctionDealValidationDecorator.BuyerOnlyMessage);
        Assert.Empty(inner.Invocations);
    }

    // ---------- Cancellation ----------

    [Theory]
    [InlineData("confirm")]
    [InlineData("cancel")]
    [InlineData("offer-next")]
    [InlineData("release")]
    [InlineData("accept")]
    [InlineData("decline")]
    [InlineData("add")]
    [InlineData("skip")]
    public async Task EveryMethod_WithACancelledToken_Throws(string method)
    {
        await using var db = CreateDbContext();
        var decorator = CreateDecorator(db, Guid.NewGuid());
        var cancelled = new CancellationToken(true);
        var id = Guid.NewGuid();

        Func<Task> call = method switch
        {
            "confirm" => () => decorator.ConfirmReceiptAsync(id, cancelled),
            "cancel" => () => decorator.CancelAsync(id, cancelled),
            "offer-next" => () => decorator.OfferNextAsync(id, cancelled),
            "release" => () => decorator.ReleaseAsync(id, cancelled),
            "accept" => () => decorator.AcceptOfferAsync(id, cancelled),
            "decline" => () => decorator.DeclineOfferAsync(id, cancelled),
            "add" => () => decorator.AddToBarAsync(id, cancelled),
            _ => () => decorator.SkipAddToBarAsync(id, cancelled),
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(call);
        Assert.Empty(inner.Invocations);
    }
}
