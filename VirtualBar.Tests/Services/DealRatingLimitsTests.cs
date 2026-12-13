using VirtualBar.Application.Common;
using VirtualBar.Domain.Enums;

namespace VirtualBar.Tests.Services;

/// <summary>When the rating window of a deal closes (#128).</summary>
public sealed class DealRatingLimitsTests
{
    private static readonly DateTime CompletedAt = new(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime CancelledAt = new(2026, 11, 2, 10, 0, 0, DateTimeKind.Utc);

    private static readonly TimeSpan Window = TimeSpan.FromDays(14);

    [Fact]
    public void RatingClosesAt_WhenTheBuyerConfirmedReceipt_IsTheWindowAfterIt() =>
        Assert.Equal(CompletedAt.AddDays(14), DealRatingLimits.RatingClosesAt(OfferStatus.Accepted, CompletedAt, null, Window));

    [Fact]
    public void RatingClosesAt_WhenOneSideCancelled_IsTheWindowAfterIt() =>
        Assert.Equal(CancelledAt.AddDays(14), DealRatingLimits.RatingClosesAt(OfferStatus.Cancelled, null, CancelledAt, Window));

    [Fact]
    public void RatingClosesAt_FollowsTheWindowItIsGiven() =>
        Assert.Equal(
            CompletedAt.AddDays(3),
            DealRatingLimits.RatingClosesAt(OfferStatus.Accepted, CompletedAt, null, TimeSpan.FromDays(3)));

    [Fact]
    public void RatingClosesAt_WhenAnOfferWasAcceptedBeforeDealsHadACompletion_IsNull() =>
        Assert.Null(DealRatingLimits.RatingClosesAt(OfferStatus.Accepted, null, null, Window));

    [Fact]
    public void RatingClosesAt_WhenACancelledOfferHasNoCancellationTime_IsNull() =>
        Assert.Null(DealRatingLimits.RatingClosesAt(OfferStatus.Cancelled, null, null, Window));

    [Theory]
    [InlineData(OfferStatus.Pending)]
    [InlineData(OfferStatus.Declined)]
    [InlineData(OfferStatus.Withdrawn)]
    [InlineData(OfferStatus.AwaitingReceipt)]
    public void RatingClosesAt_WhenTheDealHasNotEnded_IsNull(OfferStatus status) =>
        Assert.Null(DealRatingLimits.RatingClosesAt(status, CompletedAt, CancelledAt, Window));

    [Fact]
    public void RatingClosesAt_WhenAnAuctionDealCompleted_IsTheWindowAfterTheReceipt() =>
        Assert.Equal(CompletedAt.AddDays(14), DealRatingLimits.RatingClosesAt(AuctionDealStatus.Completed, CompletedAt, null, Window));

    [Fact]
    public void RatingClosesAt_WhenAnAuctionDealWasCancelled_IsTheWindowAfterTheCancel() =>
        Assert.Equal(CancelledAt.AddDays(14), DealRatingLimits.RatingClosesAt(AuctionDealStatus.Cancelled, null, CancelledAt, Window));

    [Theory]
    [InlineData(AuctionDealStatus.Offered)]
    [InlineData(AuctionDealStatus.AwaitingReceipt)]
    [InlineData(AuctionDealStatus.Declined)]
    [InlineData(AuctionDealStatus.Expired)]
    public void RatingClosesAt_WhenAnAuctionDealHasNotEnded_IsNull(AuctionDealStatus status) =>
        Assert.Null(DealRatingLimits.RatingClosesAt(status, CompletedAt, CancelledAt, Window));
}

