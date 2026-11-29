using VirtualBar.Application.Common;
using VirtualBar.Domain.Enums;

namespace VirtualBar.Tests.Services;

/// <summary>When the rating window of a deal closes (#128).</summary>
public sealed class DealRatingLimitsTests
{
    private static readonly DateTime CompletedAt = new(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime CancelledAt = new(2026, 11, 2, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void RatingClosesAt_WhenTheBuyerConfirmedReceipt_IsFourteenDaysAfterIt() =>
        Assert.Equal(CompletedAt.AddDays(14), DealRatingLimits.RatingClosesAt(OfferStatus.Accepted, CompletedAt, null));

    [Fact]
    public void RatingClosesAt_WhenOneSideCancelled_IsFourteenDaysAfterIt() =>
        Assert.Equal(CancelledAt.AddDays(14), DealRatingLimits.RatingClosesAt(OfferStatus.Cancelled, null, CancelledAt));

    [Fact]
    public void RatingClosesAt_WhenAnOfferWasAcceptedBeforeDealsHadACompletion_IsNull() =>
        Assert.Null(DealRatingLimits.RatingClosesAt(OfferStatus.Accepted, null, null));

    [Fact]
    public void RatingClosesAt_WhenACancelledOfferHasNoCancellationTime_IsNull() =>
        Assert.Null(DealRatingLimits.RatingClosesAt(OfferStatus.Cancelled, null, null));

    [Theory]
    [InlineData(OfferStatus.Pending)]
    [InlineData(OfferStatus.Declined)]
    [InlineData(OfferStatus.Withdrawn)]
    [InlineData(OfferStatus.AwaitingReceipt)]
    public void RatingClosesAt_WhenTheDealHasNotEnded_IsNull(OfferStatus status) =>
        Assert.Null(DealRatingLimits.RatingClosesAt(status, CompletedAt, CancelledAt));
}
