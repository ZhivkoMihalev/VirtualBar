using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using VirtualBar.Application.Common;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Services;
using static VirtualBar.Tests.Services.AuctionTestSupport;

namespace VirtualBar.Tests.Services;

/// <summary>
/// <see cref="E2eAuctionService"/> (#215) on SQLite: the E2E suite's way to end an auction now, with the closer the job
/// runs.
/// </summary>
public sealed class E2eAuctionServiceTests
{
    private static DateTime Now => Start.UtcDateTime;

    [Fact]
    public async Task EndNowAsync_WhenTheAuctionRuns_MovesItsEndIntoThePastAndRunsTheCloser()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id, quantity: 1, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], endsAt: Now.AddDays(3));
        var closer = new Mock<IAuctionCloser>();

        var result = await new E2eAuctionService(db, closer.Object, Clock()).EndNowAsync(auction.Id, CancellationToken.None);

        Assert.True(result.Success);
        await using var check = OtherContext(db);
        var stored = await check.Auctions.SingleAsync();
        Assert.Equal(Now.AddSeconds(-1), stored.EndsAt);
        Assert.Equal(Now, stored.UpdatedAt);
        closer.Verify(c => c.CloseEndedAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task EndNowAsync_WithTheRealCloser_SellsTheLotToTheLeader()
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var leader = SeedUser(db, "Leader");
        var bottle = SeedBottle(db, seller.Id, quantity: 1, reservedQuantity: 1);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], currentPrice: 120m, leadingBidderId: leader.Id, bidsCount: 1);
        SeedBid(db, auction.Id, leader.Id, 120m);
        var clock = Clock();
        var closer = new AuctionCloser(db, Mock.Of<INotificationService>(), Options.Create(new AuctionOptions()), clock,
            new ListLogger<AuctionCloser>());

        var result = await new E2eAuctionService(db, closer, clock).EndNowAsync(auction.Id, CancellationToken.None);

        Assert.True(result.Success);
        await using var check = OtherContext(db);
        Assert.Equal(AuctionStatus.Sold, (await check.Auctions.SingleAsync()).Status);
        var deal = await check.AuctionDeals.SingleAsync();
        Assert.Equal((leader.Id, 120m, AuctionDealStatus.AwaitingReceipt), (deal.BuyerId, deal.Price, deal.Status));
    }

    [Theory]
    [InlineData(AuctionStatus.Sold, false)]
    [InlineData(AuctionStatus.Unsold, false)]
    [InlineData(AuctionStatus.Cancelled, false)]
    [InlineData(AuctionStatus.Active, true)]
    public async Task EndNowAsync_WhenTheAuctionIsNotRunning_AnswersNotFoundAndChangesNothing(AuctionStatus status, bool isDeleted)
    {
        await using var db = CreateSqliteDbContext();
        var seller = SeedUser(db, "Seller");
        var bottle = SeedBottle(db, seller.Id);
        var endsAt = Now.AddDays(-2);
        var auction = SeedAuction(db, seller.Id, [(bottle.Id, 1)], endsAt: endsAt, status: status, isDeleted: isDeleted);
        var closer = new Mock<IAuctionCloser>();

        var result = await new E2eAuctionService(db, closer.Object, Clock()).EndNowAsync(auction.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
        await using var check = OtherContext(db);
        Assert.Equal(endsAt, (await check.Auctions.SingleAsync()).EndsAt);
        closer.Verify(c => c.CloseEndedAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task EndNowAsync_WhenNoAuctionHasTheId_AnswersNotFound()
    {
        await using var db = CreateSqliteDbContext();
        var closer = new Mock<IAuctionCloser>();

        var result = await new E2eAuctionService(db, closer.Object, Clock()).EndNowAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
        Assert.Equal("No running auction has this id.", result.Error);
        closer.Verify(c => c.CloseEndedAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
