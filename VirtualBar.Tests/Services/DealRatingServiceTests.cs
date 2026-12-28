using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Ratings;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Decorators;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Tests.Services;

/// <summary>The ratings buyer and seller give each other after a deal (#128).</summary>
public sealed class DealRatingServiceTests
{
    private const string BottleName = "Ardbeg Uigeadail";

    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static AppDbContext CreateSqliteDbContext()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;
        var db = new AppDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private static ICurrentUser CreateCurrentUser(Guid userId)
    {
        var mock = new Mock<ICurrentUser>();
        mock.Setup(u => u.UserId).Returns(userId);
        mock.Setup(u => u.IsAuthenticated).Returns(true);
        return mock.Object;
    }

    private static IOptions<DealRatingOptions> Window(int days = DealRatingOptions.DefaultRatingWindowDays) =>
        Options.Create(new DealRatingOptions { RatingWindowDays = days });

    private static DealRatingService CreateInnerService(
        AppDbContext db, Guid currentUserId, INotificationService? notificationService = null, int windowDays = DealRatingOptions.DefaultRatingWindowDays) =>
        new(db, CreateCurrentUser(currentUserId), notificationService ?? Mock.Of<INotificationService>(), Window(windowDays));

    private static IDealRatingService CreateService(
        AppDbContext db, Guid currentUserId, INotificationService? notificationService = null, int windowDays = DealRatingOptions.DefaultRatingWindowDays) =>
        new DealRatingValidationDecorator(
            CreateInnerService(db, currentUserId, notificationService, windowDays), db, CreateCurrentUser(currentUserId), Window(windowDays));

    private static AppUser SeedUser(AppDbContext db, string displayName, string? avatarUrl = null)
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = $"{displayName}@example.com",
            Email = $"{displayName}@example.com",
            DisplayName = displayName,
            AvatarUrl = avatarUrl,
        };
        db.Users.Add(user);
        db.SaveChanges();
        return user;
    }

    private sealed record Deal(AppUser Buyer, AppUser Seller, Offer Offer);

    /// <summary>
    /// A deal between a new buyer and seller that ended <paramref name="endedDaysAgo"/> days ago: the buyer confirmed
    /// receipt (<see cref="OfferStatus.Accepted"/>) or one side cancelled (<see cref="OfferStatus.Cancelled"/>).
    /// </summary>
    private static Deal SeedDeal(
        AppDbContext db,
        OfferStatus status = OfferStatus.Accepted,
        double endedDaysAgo = 1,
        bool withEndTime = true,
        bool isDeleted = false,
        AppUser? buyer = null,
        AppUser? seller = null)
    {
        buyer ??= SeedUser(db, $"Buyer {Guid.NewGuid():N}");
        seller ??= SeedUser(db, $"Seller {Guid.NewGuid():N}");

        var bottle = new Bottle
        {
            UserId = seller.Id,
            Name = BottleName,
            Category = SpiritCategory.Whisky,
            Condition = BottleCondition.Sealed,
        };
        db.Bottles.Add(bottle);

        var endedAt = DateTime.UtcNow.AddDays(-endedDaysAgo);
        var offer = new Offer
        {
            BottleId = bottle.Id,
            BuyerId = buyer.Id,
            SellerId = seller.Id,
            OfferedPrice = 120m,
            Currency = "EUR",
            Status = status,
            CompletedAt = status == OfferStatus.Accepted && withEndTime ? endedAt : null,
            CancelledAt = status == OfferStatus.Cancelled && withEndTime ? endedAt : null,
            IsDeleted = isDeleted,
        };
        db.Offers.Add(offer);
        db.SaveChanges();

        return new Deal(buyer, seller, offer);
    }

    private static DealRating SeedRating(
        AppDbContext db,
        Offer offer,
        Guid raterId,
        int stars = 5,
        string? comment = null,
        bool isDeleted = false,
        DateTime? createdAt = null)
    {
        var raterIsBuyer = raterId == offer.BuyerId;
        var rating = new DealRating
        {
            OfferId = offer.Id,
            RaterId = raterId,
            RatedUserId = raterIsBuyer ? offer.SellerId : offer.BuyerId,
            RatedAs = raterIsBuyer ? DealRole.Seller : DealRole.Buyer,
            Stars = stars,
            Comment = comment,
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? DateTime.UtcNow : null,
        };
        if (createdAt is not null)
            rating.CreatedAt = createdAt.Value;
        db.DealRatings.Add(rating);
        db.SaveChanges();
        return rating;
    }

    private static RateDealRequest Rate(int stars = 5, string? comment = null) => new() { Stars = stars, Comment = comment };

    #region RateAsync

    [Fact]
    public async Task RateAsync_WhenTheBuyerRatesACompletedDeal_RatesTheSellerAsSeller()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.RateAsync(deal.Offer.Id, Rate(4, "Well packed, quick to answer."), CancellationToken.None);

        Assert.True(result.Success);
        var rating = result.Data!;
        Assert.Equal(deal.Offer.Id, rating.OfferId);
        Assert.Equal(deal.Buyer.Id, rating.RaterId);
        Assert.Equal(deal.Buyer.DisplayName, rating.RaterDisplayName);
        Assert.Equal(deal.Seller.Id, rating.RatedUserId);
        Assert.Equal(DealRole.Seller, rating.RatedAs);
        Assert.Equal(4, rating.Stars);
        Assert.Equal("Well packed, quick to answer.", rating.Comment);
        Assert.True(rating.DealCompleted);
        Assert.False(rating.IsShown);

        var saved = await db.DealRatings.SingleAsync();
        Assert.Equal(deal.Seller.Id, saved.RatedUserId);
        Assert.Equal(DealRole.Seller, saved.RatedAs);
    }

    [Fact]
    public async Task RateAsync_WhenTheSellerRates_RatesTheBuyerAsBuyer()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        var service = CreateService(db, deal.Seller.Id);

        var result = await service.RateAsync(deal.Offer.Id, Rate(5), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(deal.Buyer.Id, result.Data!.RatedUserId);
        Assert.Equal(DealRole.Buyer, result.Data.RatedAs);
    }

    [Fact]
    public async Task RateAsync_WhenTheDealWasCancelled_SavesTheRatingOfACancelledDeal()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db, OfferStatus.Cancelled, endedDaysAgo: 13);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.RateAsync(deal.Offer.Id, Rate(2, "Cancelled after a week of silence."), CancellationToken.None);

        Assert.True(result.Success);
        Assert.False(result.Data!.DealCompleted);
        Assert.False(result.Data.IsShown);
    }

    [Fact]
    public async Task RateAsync_WhenTheOtherSideHasRatedAlready_ShowsBothRatings()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        SeedRating(db, deal.Offer, deal.Seller.Id);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.RateAsync(deal.Offer.Id, Rate(5), CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(result.Data!.IsShown);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RateAsync_WhenTheCommentIsBlank_SavesNoComment(string? comment)
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.RateAsync(deal.Offer.Id, Rate(5, comment), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.Comment);
        Assert.Null((await db.DealRatings.SingleAsync()).Comment);
    }

    [Fact]
    public async Task RateAsync_WhenTheCommentIsAtTheLimitOnceTrimmed_SavesItTrimmed()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        var service = CreateService(db, deal.Buyer.Id);
        var comment = new string('a', DealRatingLimits.MaxCommentLength);

        var result = await service.RateAsync(deal.Offer.Id, Rate(5, $"  {comment}  "), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(comment, result.Data!.Comment);
    }

    [Fact]
    public async Task RateAsync_WhenSaved_NotifiesTheRatedCollectorWithTheBottleButNoStars()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        var notifications = new Mock<INotificationService>();
        var service = CreateService(db, deal.Buyer.Id, notifications.Object);

        await service.RateAsync(deal.Offer.Id, Rate(1), CancellationToken.None);

        notifications.Verify(n => n.CreateAsync(
            deal.Seller.Id, NotificationType.DealRated, deal.Offer.Id, BottleName, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(-1)]
    public async Task RateAsync_WhenTheStarsAreOutOfRange_ReturnsFail(int stars)
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.RateAsync(deal.Offer.Id, Rate(stars), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("Stars must be between 1 and 5.", result.Error);
        Assert.Empty(db.DealRatings);
    }

    [Fact]
    public async Task RateAsync_WhenTheCommentIsTooLong_ReturnsFail()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.RateAsync(
            deal.Offer.Id, Rate(5, new string('a', DealRatingLimits.MaxCommentLength + 1)), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("Comment must be 500 characters or fewer.", result.Error);
    }

    [Fact]
    public async Task RateAsync_WhenTheOfferDoesNotExist_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());

        var result = await service.RateAsync(Guid.NewGuid(), Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
        Assert.Equal("Offer not found.", result.Error);
    }

    [Fact]
    public async Task RateAsync_WhenTheOfferIsDeleted_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db, isDeleted: true);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.RateAsync(deal.Offer.Id, Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
    }

    [Fact]
    public async Task RateAsync_WhenTheCallerIsNeitherBuyerNorSeller_ReturnsForbidden()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        var stranger = SeedUser(db, "Stranger");
        var service = CreateService(db, stranger.Id);

        var result = await service.RateAsync(deal.Offer.Id, Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.ErrorCode);
        Assert.Empty(db.DealRatings);
    }

    [Theory]
    [InlineData(OfferStatus.Pending)]
    [InlineData(OfferStatus.Declined)]
    [InlineData(OfferStatus.Withdrawn)]
    [InlineData(OfferStatus.AwaitingReceipt)]
    public async Task RateAsync_WhenTheDealHasNotEnded_ReturnsFail(OfferStatus status)
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db, status);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.RateAsync(deal.Offer.Id, Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("Only a completed or cancelled deal can be rated.", result.Error);
    }

    [Fact]
    public async Task RateAsync_WhenTheOfferWasAcceptedBeforeDealsHadACompletion_ReturnsFail()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db, OfferStatus.Accepted, withEndTime: false);
        var service = CreateService(db, deal.Seller.Id);

        var result = await service.RateAsync(deal.Offer.Id, Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("Only a completed or cancelled deal can be rated.", result.Error);
    }

    [Theory]
    [InlineData(OfferStatus.Accepted)]
    [InlineData(OfferStatus.Cancelled)]
    public async Task RateAsync_WhenTheFourteenDaysHavePassed_ReturnsFail(OfferStatus status)
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db, status, endedDaysAgo: 14.01);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.RateAsync(deal.Offer.Id, Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("The time to rate this deal has passed.", result.Error);
    }

    [Fact]
    public async Task RateAsync_WhenTheCallerHasRatedTheDealAlready_ReturnsConflict()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        SeedRating(db, deal.Offer, deal.Buyer.Id, stars: 3);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.RateAsync(deal.Offer.Id, Rate(5), CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal("You have already rated this deal.", result.Error);
        Assert.Equal(3, (await db.DealRatings.SingleAsync()).Stars);
    }

    [Fact]
    public async Task RateAsync_WhenTheCallersEarlierRatingIsDeleted_SavesANewOne()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        SeedRating(db, deal.Offer, deal.Buyer.Id, stars: 3, isDeleted: true);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.RateAsync(deal.Offer.Id, Rate(5), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(5, result.Data!.Stars);
    }

    [Fact]
    public async Task RateAsync_WhenADuplicateSlipsPastTheCheck_ReturnsConflictAndNotifiesNobody()
    {
        var db = CreateSqliteDbContext();
        var deal = SeedDeal(db);
        SeedRating(db, deal.Offer, deal.Buyer.Id, stars: 3);
        var notifications = new Mock<INotificationService>();
        var inner = CreateInnerService(db, deal.Buyer.Id, notifications.Object);

        var result = await inner.RateAsync(deal.Offer.Id, Rate(5), CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal("You have already rated this deal.", result.Error);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.DealRatings.CountAsync());
        notifications.Verify(n => n.CreateAsync(
            It.IsAny<Guid>(), It.IsAny<NotificationType>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RateAsync_WithACancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.RateAsync(Guid.NewGuid(), Rate(), cancellation.Token));
    }

    #endregion

    #region UpdateRatingAsync

    [Fact]
    public async Task UpdateRatingAsync_WhenTheRatingIsHidden_ChangesTheStarsAndTheComment()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        var rating = SeedRating(db, deal.Offer, deal.Buyer.Id, stars: 2, comment: "Slow.");
        var before = rating.UpdatedAt;
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.UpdateRatingAsync(deal.Offer.Id, Rate(4, "  Slow, but well packed.  "), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(4, result.Data!.Stars);
        Assert.Equal("Slow, but well packed.", result.Data.Comment);
        Assert.False(result.Data.IsShown);
        var saved = await db.DealRatings.SingleAsync();
        Assert.Equal(4, saved.Stars);
        Assert.True(saved.UpdatedAt >= before);
    }

    [Fact]
    public async Task UpdateRatingAsync_WhenTheCommentIsBlanked_RemovesIt()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        SeedRating(db, deal.Offer, deal.Seller.Id, comment: "Paid at once.");
        var service = CreateService(db, deal.Seller.Id);

        var result = await service.UpdateRatingAsync(deal.Offer.Id, Rate(5, " "), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.Comment);
    }

    [Fact]
    public async Task UpdateRatingAsync_WhenTheStarsAreOutOfRange_ReturnsFail()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        SeedRating(db, deal.Offer, deal.Buyer.Id, stars: 2);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.UpdateRatingAsync(deal.Offer.Id, Rate(6), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal(2, (await db.DealRatings.SingleAsync()).Stars);
    }

    [Fact]
    public async Task UpdateRatingAsync_WhenTheCommentIsTooLong_ReturnsFail()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        SeedRating(db, deal.Offer, deal.Buyer.Id);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.UpdateRatingAsync(
            deal.Offer.Id, Rate(5, new string('a', DealRatingLimits.MaxCommentLength + 1)), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
    }

    [Fact]
    public async Task UpdateRatingAsync_WhenTheOfferDoesNotExist_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());

        var result = await service.UpdateRatingAsync(Guid.NewGuid(), Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
        Assert.Equal("Offer not found.", result.Error);
    }

    [Fact]
    public async Task UpdateRatingAsync_WhenTheCallerIsNeitherBuyerNorSeller_ReturnsForbidden()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        SeedRating(db, deal.Offer, deal.Buyer.Id, stars: 2);
        var stranger = SeedUser(db, "Stranger");
        var service = CreateService(db, stranger.Id);

        var result = await service.UpdateRatingAsync(deal.Offer.Id, Rate(5), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.ErrorCode);
        Assert.Equal(2, (await db.DealRatings.SingleAsync()).Stars);
    }

    [Fact]
    public async Task UpdateRatingAsync_WhenTheCallerHasNotRatedTheDeal_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        SeedRating(db, deal.Offer, deal.Seller.Id);
        SeedRating(db, deal.Offer, deal.Buyer.Id, isDeleted: true);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.UpdateRatingAsync(deal.Offer.Id, Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
        Assert.Equal("You have not rated this deal.", result.Error);
    }

    [Fact]
    public async Task UpdateRatingAsync_WhenTheOtherSideHasRated_ReturnsConflictAndKeepsTheRating()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db);
        SeedRating(db, deal.Offer, deal.Buyer.Id, stars: 5);
        SeedRating(db, deal.Offer, deal.Seller.Id, stars: 1);
        var service = CreateService(db, deal.Buyer.Id);

        var result = await service.UpdateRatingAsync(deal.Offer.Id, Rate(1), CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal("A rating that already shows cannot be changed.", result.Error);
        Assert.Equal(5, (await db.DealRatings.SingleAsync(r => r.RaterId == deal.Buyer.Id)).Stars);
    }

    [Fact]
    public async Task UpdateRatingAsync_WhenTheFourteenDaysHavePassed_ReturnsConflict()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db, OfferStatus.Cancelled, endedDaysAgo: 15);
        SeedRating(db, deal.Offer, deal.Seller.Id);
        var service = CreateService(db, deal.Seller.Id);

        var result = await service.UpdateRatingAsync(deal.Offer.Id, Rate(1), CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
    }

    /// <summary>No rating can be given to a deal without an end, but one in the data is treated as final.</summary>
    [Fact]
    public async Task UpdateRatingAsync_WhenTheDealHasNoEnd_ReturnsConflict()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db, OfferStatus.Accepted, withEndTime: false);
        SeedRating(db, deal.Offer, deal.Seller.Id);
        var service = CreateService(db, deal.Seller.Id);

        var result = await service.UpdateRatingAsync(deal.Offer.Id, Rate(1), CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
    }

    [Fact]
    public async Task UpdateRatingAsync_WithACancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.UpdateRatingAsync(Guid.NewGuid(), Rate(), cancellation.Token));
    }

    #endregion

    #region GetUserRatingsAsync

    [Fact]
    public async Task GetUserRatingsAsync_WhenTheCollectorHasNoRating_ReturnsAnEmptySummary()
    {
        var db = CreateDbContext();
        var collector = SeedUser(db, "Collector");
        var service = CreateService(db, Guid.NewGuid());

        var result = await service.GetUserRatingsAsync(collector.Id, 1, 10, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.Average);
        Assert.Equal(0, result.Data.Count);
        Assert.Equal(0, result.Data.AsSellerCount);
        Assert.Equal(0, result.Data.AsBuyerCount);
        Assert.Empty(result.Data.Items);
        Assert.False(result.Data.HasMore);
    }

    [Fact]
    public async Task GetUserRatingsAsync_CountsOnlyTheShownRatings()
    {
        var db = CreateDbContext();
        var collector = SeedUser(db, "Collector");

        // Both sides rated: shown.
        var bothRated = SeedDeal(db, seller: collector);
        SeedRating(db, bothRated.Offer, bothRated.Buyer.Id, stars: 5);
        SeedRating(db, bothRated.Offer, collector.Id, stars: 4);

        // Only the other side rated, and the window is still open: hidden.
        var hidden = SeedDeal(db, seller: collector, endedDaysAgo: 3);
        SeedRating(db, hidden.Offer, hidden.Buyer.Id, stars: 1);

        // Only the other side rated, and the window has closed: shown.
        var closed = SeedDeal(db, OfferStatus.Cancelled, endedDaysAgo: 20, buyer: collector);
        SeedRating(db, closed.Offer, closed.Seller.Id, stars: 2);

        // Deleted: counts nowhere.
        var deleted = SeedDeal(db, seller: collector, endedDaysAgo: 30);
        SeedRating(db, deleted.Offer, deleted.Buyer.Id, stars: 1, isDeleted: true);

        var service = CreateService(db, Guid.NewGuid());

        var result = await service.GetUserRatingsAsync(collector.Id, 1, 10, CancellationToken.None);

        var ratings = result.Data!;
        Assert.Equal(2, ratings.Count);
        Assert.Equal(3.5, ratings.Average);
        Assert.Equal(1, ratings.AsSellerCount);
        Assert.Equal(1, ratings.AsBuyerCount);
        Assert.Equal([5, 2], ratings.Items.Select(r => r.Stars).OrderDescending());
        Assert.All(ratings.Items, r => Assert.Equal(collector.Id, r.RatedUserId));
        Assert.All(ratings.Items, r => Assert.True(r.IsShown));
        Assert.Contains(ratings.Items, r => r.DealCompleted);
        Assert.Contains(ratings.Items, r => !r.DealCompleted);
    }

    [Fact]
    public async Task GetUserRatingsAsync_PagesTheRatingsNewestFirst()
    {
        var db = CreateDbContext();
        var collector = SeedUser(db, "Collector");
        var rater = SeedUser(db, "Rater", avatarUrl: "/uploads/avatars/rater.png");
        var now = DateTime.UtcNow;
        foreach (var (stars, hoursAgo) in new[] { (3, 3), (5, 1), (4, 2) })
        {
            var deal = SeedDeal(db, endedDaysAgo: 20, buyer: rater, seller: collector);
            SeedRating(db, deal.Offer, rater.Id, stars: stars, createdAt: now.AddHours(-hoursAgo));
        }

        var service = CreateService(db, Guid.NewGuid());

        var first = await service.GetUserRatingsAsync(collector.Id, 1, 2, CancellationToken.None);
        var second = await service.GetUserRatingsAsync(collector.Id, 2, 2, CancellationToken.None);

        Assert.Equal([5, 4], first.Data!.Items.Select(r => r.Stars));
        Assert.True(first.Data.HasMore);
        Assert.Equal([3], second.Data!.Items.Select(r => r.Stars));
        Assert.False(second.Data.HasMore);
        Assert.Equal(3, second.Data.Count);
        var newest = first.Data.Items[0];
        Assert.Equal("Rater", newest.RaterDisplayName);
        Assert.Equal("/uploads/avatars/rater.png", newest.RaterAvatarUrl);
    }

    [Fact]
    public async Task GetUserRatingsAsync_WhenThePageIsBelowOne_ReturnsTheFirstPage()
    {
        var db = CreateDbContext();
        var collector = SeedUser(db, "Collector");
        var deal = SeedDeal(db, endedDaysAgo: 20, seller: collector);
        SeedRating(db, deal.Offer, deal.Buyer.Id);
        var service = CreateService(db, Guid.NewGuid());

        var result = await service.GetUserRatingsAsync(collector.Id, 0, 10, CancellationToken.None);

        Assert.Single(result.Data!.Items);
    }

    [Fact]
    public async Task GetUserRatingsAsync_WhenThePageIsBeyondTheLimit_ReturnsFail()
    {
        var db = CreateDbContext();
        var collector = SeedUser(db, "Collector");
        var service = CreateService(db, Guid.NewGuid());

        var result = await service.GetUserRatingsAsync(collector.Id, DealRatingLimits.MaxPage + 1, 10, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("Page is out of range.", result.Error);
    }

    [Theory]
    [InlineData(0, DealRatingLimits.DefaultPageSize)]
    [InlineData(DealRatingLimits.MaxPageSize + 1, DealRatingLimits.MaxPageSize)]
    public async Task GetUserRatingsAsync_ClampsThePageSize(int pageSize, int expected)
    {
        var db = CreateDbContext();
        var collector = SeedUser(db, "Collector");
        var deal = SeedDeal(db, endedDaysAgo: 20, seller: collector);
        for (var i = 0; i <= DealRatingLimits.MaxPageSize; i++)
            SeedRating(db, deal.Offer, deal.Buyer.Id);
        var service = CreateService(db, Guid.NewGuid());

        var result = await service.GetUserRatingsAsync(collector.Id, 1, pageSize, CancellationToken.None);

        Assert.Equal(expected, result.Data!.Items.Count);
        Assert.True(result.Data.HasMore);
    }

    [Fact]
    public async Task GetUserRatingsAsync_WhenTheCollectorDoesNotExist_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());

        var result = await service.GetUserRatingsAsync(Guid.NewGuid(), 1, 10, CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
        Assert.Equal("User not found.", result.Error);
    }

    [Fact]
    public async Task GetUserRatingsAsync_WithACancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.GetUserRatingsAsync(Guid.NewGuid(), 1, 10, cancellation.Token));
    }

    #endregion

    #region The configured window (DealRatings:RatingWindowDays)

    [Fact]
    public async Task RateAsync_WhenTheConfiguredWindowIsShorter_ClosesRatingSooner()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db, endedDaysAgo: 8);
        var service = CreateService(db, deal.Buyer.Id, windowDays: 7);

        var result = await service.RateAsync(deal.Offer.Id, Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("The time to rate this deal has passed.", result.Error);
    }

    [Fact]
    public async Task RateAsync_WhenTheConfiguredWindowIsLonger_StillTakesTheRating()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db, endedDaysAgo: 20);
        var service = CreateService(db, deal.Buyer.Id, windowDays: 30);

        var result = await service.RateAsync(deal.Offer.Id, Rate(), CancellationToken.None);

        Assert.True(result.Success);
        Assert.False(result.Data!.IsShown);
    }

    [Fact]
    public async Task GetUserRatingsAsync_WhenTheConfiguredWindowIsLonger_KeepsAOneSidedRatingHidden()
    {
        var db = CreateDbContext();
        var collector = SeedUser(db, "Collector");
        var deal = SeedDeal(db, endedDaysAgo: 20, seller: collector);
        SeedRating(db, deal.Offer, deal.Buyer.Id);

        var withDefault = await CreateService(db, Guid.NewGuid()).GetUserRatingsAsync(collector.Id, 1, 10, CancellationToken.None);
        var withLonger = await CreateService(db, Guid.NewGuid(), windowDays: 30).GetUserRatingsAsync(collector.Id, 1, 10, CancellationToken.None);

        Assert.Equal(1, withDefault.Data!.Count);
        Assert.Equal(0, withLonger.Data!.Count);
    }

    [Fact]
    public async Task UpdateRatingAsync_WhenTheConfiguredWindowIsLonger_StillChangesAOneSidedRating()
    {
        var db = CreateDbContext();
        var deal = SeedDeal(db, endedDaysAgo: 20);
        SeedRating(db, deal.Offer, deal.Buyer.Id, stars: 2);
        var service = CreateService(db, deal.Buyer.Id, windowDays: 30);

        var result = await service.UpdateRatingAsync(deal.Offer.Id, Rate(4), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(4, result.Data!.Stars);
    }

    #endregion

    #region Auction deals (#215)

    private const string AuctionTitle = "Islay pair";

    private sealed record AuctionSale(AppUser Buyer, AppUser Seller, Auction Auction, AuctionDeal Deal);

    /// <summary>
    /// An auction deal between a new buyer and seller that ended <paramref name="endedDaysAgo"/> days ago: the buyer
    /// confirmed receipt (<see cref="AuctionDealStatus.Completed"/>) or one side cancelled
    /// (<see cref="AuctionDealStatus.Cancelled"/>). Any other status has not ended.
    /// </summary>
    private static AuctionSale SeedAuctionDeal(
        AppDbContext db,
        AuctionDealStatus status = AuctionDealStatus.Completed,
        double endedDaysAgo = 1,
        bool isDeleted = false,
        AppUser? buyer = null,
        AppUser? seller = null)
    {
        buyer ??= SeedUser(db, $"Buyer {Guid.NewGuid():N}");
        seller ??= SeedUser(db, $"Seller {Guid.NewGuid():N}");

        var auction = new Auction
        {
            SellerId = seller.Id,
            Title = AuctionTitle,
            Currency = "EUR",
            StartingPrice = 100m,
            StartsAt = DateTime.UtcNow.AddDays(-endedDaysAgo - 8),
            EndsAt = DateTime.UtcNow.AddDays(-endedDaysAgo - 1),
            Status = AuctionStatus.Sold,
            TermsAcceptedAt = DateTime.UtcNow.AddDays(-endedDaysAgo - 8),
        };
        db.Auctions.Add(auction);

        var endedAt = DateTime.UtcNow.AddDays(-endedDaysAgo);
        var deal = new AuctionDeal
        {
            AuctionId = auction.Id,
            BuyerId = buyer.Id,
            Price = 180m,
            Status = status,
            CompletedAt = status == AuctionDealStatus.Completed ? endedAt : null,
            CancelledAt = status == AuctionDealStatus.Cancelled ? endedAt : null,
            IsDeleted = isDeleted,
        };
        db.AuctionDeals.Add(deal);
        db.SaveChanges();

        return new AuctionSale(buyer, seller, auction, deal);
    }

    private static DealRating SeedAuctionRating(AppDbContext db, AuctionSale sale, Guid raterId, int stars = 5)
    {
        var raterIsBuyer = raterId == sale.Buyer.Id;
        var rating = new DealRating
        {
            AuctionDealId = sale.Deal.Id,
            RaterId = raterId,
            RatedUserId = raterIsBuyer ? sale.Seller.Id : sale.Buyer.Id,
            RatedAs = raterIsBuyer ? DealRole.Seller : DealRole.Buyer,
            Stars = stars,
        };
        db.DealRatings.Add(rating);
        db.SaveChanges();
        return rating;
    }

    [Fact]
    public async Task RateAuctionDealAsync_WhenTheBuyerRatesACompletedDeal_RatesTheSellerAndNotifiesAboutTheAuction()
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db);
        var notifications = new Mock<INotificationService>();
        var service = CreateService(db, sale.Buyer.Id, notifications.Object);

        var result = await service.RateAuctionDealAsync(sale.Deal.Id, Rate(4, "  Well packed.  "), CancellationToken.None);

        Assert.True(result.Success);
        var rating = result.Data!;
        Assert.Equal(DealKind.Auction, rating.Kind);
        Assert.Null(rating.OfferId);
        Assert.Equal(sale.Deal.Id, rating.AuctionDealId);
        Assert.Equal(sale.Auction.Id, rating.AuctionId);
        Assert.Equal(AuctionTitle, rating.DealTitle);
        Assert.Equal(sale.Seller.Id, rating.RatedUserId);
        Assert.Equal(DealRole.Seller, rating.RatedAs);
        Assert.Equal("Well packed.", rating.Comment);
        Assert.True(rating.DealCompleted);
        Assert.False(rating.IsShown);
        notifications.Verify(n => n.CreateAsync(
            sale.Seller.Id, NotificationType.AuctionDealRated, sale.Auction.Id, AuctionTitle, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RateAuctionDealAsync_WhenTheSellerRatesACancelledDeal_RatesTheBuyerAsBuyer()
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db, AuctionDealStatus.Cancelled, endedDaysAgo: 13);
        var service = CreateService(db, sale.Seller.Id);

        var result = await service.RateAuctionDealAsync(sale.Deal.Id, Rate(2), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(sale.Buyer.Id, result.Data!.RatedUserId);
        Assert.Equal(DealRole.Buyer, result.Data.RatedAs);
        Assert.False(result.Data.DealCompleted);
    }

    [Fact]
    public async Task RateAuctionDealAsync_WhenTheOtherSideHasRatedAlready_ShowsBothRatings()
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db);
        SeedAuctionRating(db, sale, sale.Seller.Id);
        var service = CreateService(db, sale.Buyer.Id);

        var result = await service.RateAuctionDealAsync(sale.Deal.Id, Rate(5), CancellationToken.None);

        Assert.True(result.Data!.IsShown);
    }

    [Fact]
    public async Task RateAuctionDealAsync_WhenTheStarsAreOutOfRange_ReturnsFail()
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db);
        var service = CreateService(db, sale.Buyer.Id);

        var result = await service.RateAuctionDealAsync(sale.Deal.Id, Rate(6), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal(0, await db.DealRatings.CountAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RateAuctionDealAsync_WhenTheDealIsUnknownOrDeleted_ReturnsNotFound(bool seedDeleted)
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db, isDeleted: true);
        var service = CreateService(db, sale.Buyer.Id);

        var result = await service.RateAuctionDealAsync(seedDeleted ? sale.Deal.Id : Guid.NewGuid(), Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
        Assert.Equal(DealRatingValidationDecorator.DealNotFoundMessage, result.Error);
    }

    [Fact]
    public async Task RateAuctionDealAsync_WhenTheCallerIsNeitherBuyerNorSeller_ReturnsForbidden()
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db);
        var stranger = SeedUser(db, "Stranger");
        var service = CreateService(db, stranger.Id);

        var result = await service.RateAuctionDealAsync(sale.Deal.Id, Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.ErrorCode);
    }

    [Theory]
    [InlineData(AuctionDealStatus.AwaitingReceipt)]
    [InlineData(AuctionDealStatus.Offered)]
    [InlineData(AuctionDealStatus.Declined)]
    [InlineData(AuctionDealStatus.Expired)]
    public async Task RateAuctionDealAsync_WhenTheDealHasNotEnded_ReturnsFail(AuctionDealStatus status)
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db, status);
        var service = CreateService(db, sale.Buyer.Id);

        var result = await service.RateAuctionDealAsync(sale.Deal.Id, Rate(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Only a completed or cancelled deal can be rated.", result.Error);
    }

    [Theory]
    [InlineData(AuctionDealStatus.Completed)]
    [InlineData(AuctionDealStatus.Cancelled)]
    public async Task RateAuctionDealAsync_WhenTheWindowHasClosed_ReturnsFail(AuctionDealStatus status)
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db, status, endedDaysAgo: 15);
        var service = CreateService(db, sale.Buyer.Id);

        var result = await service.RateAuctionDealAsync(sale.Deal.Id, Rate(), CancellationToken.None);

        Assert.Equal("The time to rate this deal has passed.", result.Error);
    }

    [Fact]
    public async Task RateAuctionDealAsync_WhenTheCallerHasRatedTheDealAlready_ReturnsConflict()
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db);
        SeedAuctionRating(db, sale, sale.Buyer.Id);
        var service = CreateService(db, sale.Buyer.Id);

        var result = await service.RateAuctionDealAsync(sale.Deal.Id, Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(DealRatingService.AlreadyRatedMessage, result.Error);
    }

    [Fact]
    public async Task RateAuctionDealAsync_WhenTheCallerRatedAnOfferOfTheSamePair_StillTakesTheRating()
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db);
        var offer = SeedDeal(db, buyer: sale.Buyer, seller: sale.Seller);
        SeedRating(db, offer.Offer, sale.Buyer.Id);
        var service = CreateService(db, sale.Buyer.Id);

        var result = await service.RateAuctionDealAsync(sale.Deal.Id, Rate(), CancellationToken.None);

        Assert.True(result.Success);
    }

    [Fact]
    public async Task RateAuctionDealAsync_WhenADuplicateSlipsPastTheCheck_ReturnsConflictAndNotifiesNobody()
    {
        var db = CreateSqliteDbContext();
        var sale = SeedAuctionDeal(db);
        SeedAuctionRating(db, sale, sale.Buyer.Id, stars: 3);
        var notifications = new Mock<INotificationService>();
        var inner = CreateInnerService(db, sale.Buyer.Id, notifications.Object);

        var result = await inner.RateAuctionDealAsync(sale.Deal.Id, Rate(5), CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.DealRatings.CountAsync());
        notifications.Verify(n => n.CreateAsync(
            It.IsAny<Guid>(), It.IsAny<NotificationType>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RateAuctionDealAsync_WithACancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.RateAuctionDealAsync(Guid.NewGuid(), Rate(), cancellation.Token));
    }

    [Fact]
    public async Task UpdateAuctionDealRatingAsync_WhenTheRatingIsHidden_ChangesIt()
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db);
        SeedAuctionRating(db, sale, sale.Buyer.Id, stars: 2);
        var service = CreateService(db, sale.Buyer.Id);

        var result = await service.UpdateAuctionDealRatingAsync(sale.Deal.Id, Rate(4, "Arrived after all."), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(4, result.Data!.Stars);
        Assert.Equal(DealKind.Auction, result.Data.Kind);
        Assert.Equal("Arrived after all.", (await db.DealRatings.SingleAsync()).Comment);
    }

    [Fact]
    public async Task UpdateAuctionDealRatingAsync_WhenTheStarsAreOutOfRange_ReturnsFail()
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db);
        SeedAuctionRating(db, sale, sale.Buyer.Id, stars: 2);
        var service = CreateService(db, sale.Buyer.Id);

        var result = await service.UpdateAuctionDealRatingAsync(sale.Deal.Id, Rate(0), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(2, (await db.DealRatings.SingleAsync()).Stars);
    }

    [Fact]
    public async Task UpdateAuctionDealRatingAsync_WhenTheDealDoesNotExist_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());

        var result = await service.UpdateAuctionDealRatingAsync(Guid.NewGuid(), Rate(), CancellationToken.None);

        Assert.Equal(DealRatingValidationDecorator.DealNotFoundMessage, result.Error);
    }

    [Fact]
    public async Task UpdateAuctionDealRatingAsync_WhenTheCallerIsNeitherBuyerNorSeller_ReturnsForbidden()
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db);
        SeedAuctionRating(db, sale, sale.Buyer.Id);
        var service = CreateService(db, SeedUser(db, "Stranger").Id);

        var result = await service.UpdateAuctionDealRatingAsync(sale.Deal.Id, Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.ErrorCode);
    }

    [Fact]
    public async Task UpdateAuctionDealRatingAsync_WhenTheCallerHasNotRatedTheDeal_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db);
        SeedAuctionRating(db, sale, sale.Seller.Id);
        var service = CreateService(db, sale.Buyer.Id);

        var result = await service.UpdateAuctionDealRatingAsync(sale.Deal.Id, Rate(), CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
        Assert.Equal("You have not rated this deal.", result.Error);
    }

    [Fact]
    public async Task UpdateAuctionDealRatingAsync_WhenTheOtherSideHasRated_ReturnsConflict()
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db);
        SeedAuctionRating(db, sale, sale.Buyer.Id, stars: 2);
        SeedAuctionRating(db, sale, sale.Seller.Id);
        var service = CreateService(db, sale.Buyer.Id);

        var result = await service.UpdateAuctionDealRatingAsync(sale.Deal.Id, Rate(5), CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
    }

    [Fact]
    public async Task UpdateAuctionDealRatingAsync_WhenTheWindowHasClosed_ReturnsConflict()
    {
        var db = CreateDbContext();
        var sale = SeedAuctionDeal(db, endedDaysAgo: 20);
        SeedAuctionRating(db, sale, sale.Buyer.Id, stars: 2);
        var service = CreateService(db, sale.Buyer.Id);

        var result = await service.UpdateAuctionDealRatingAsync(sale.Deal.Id, Rate(5), CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal("A rating that already shows cannot be changed.", result.Error);
    }

    [Fact]
    public async Task UpdateAuctionDealRatingAsync_WithACancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.UpdateAuctionDealRatingAsync(Guid.NewGuid(), Rate(), cancellation.Token));
    }

    [Fact]
    public async Task GetUserRatingsAsync_CountsBothKindsAndSaysWhatEachDealWas()
    {
        var db = CreateDbContext();
        var collector = SeedUser(db, "Collector");
        var offer = SeedDeal(db, endedDaysAgo: 20, seller: collector);
        SeedRating(db, offer.Offer, offer.Buyer.Id, stars: 5, createdAt: DateTime.UtcNow.AddDays(-19));
        var completed = SeedAuctionDeal(db, endedDaysAgo: 20, seller: collector);
        SeedAuctionRating(db, completed, completed.Buyer.Id, stars: 4);
        var cancelled = SeedAuctionDeal(db, AuctionDealStatus.Cancelled, endedDaysAgo: 20, buyer: collector);
        SeedAuctionRating(db, cancelled, cancelled.Seller.Id, stars: 3);
        var service = CreateService(db, Guid.NewGuid());

        var ratings = (await service.GetUserRatingsAsync(collector.Id, 1, 10, CancellationToken.None)).Data!;

        Assert.Equal(3, ratings.Count);
        Assert.Equal(4, ratings.Average);
        Assert.Equal(2, ratings.AsSellerCount);
        Assert.Equal(1, ratings.AsBuyerCount);
        var ofOffer = ratings.Items.Single(r => r.Kind == DealKind.Offer);
        Assert.Equal(offer.Offer.Id, ofOffer.OfferId);
        Assert.Null(ofOffer.AuctionDealId);
        Assert.Null(ofOffer.AuctionId);
        Assert.Equal(BottleName, ofOffer.DealTitle);
        var ofLots = ratings.Items.Where(r => r.Kind == DealKind.Auction).ToList();
        Assert.All(ofLots, r => Assert.Equal(AuctionTitle, r.DealTitle));
        Assert.All(ofLots, r => Assert.Null(r.OfferId));
        Assert.Contains(ofLots, r => r.AuctionId == completed.Auction.Id && r.DealCompleted);
        Assert.Contains(ofLots, r => r.AuctionId == cancelled.Auction.Id && !r.DealCompleted);
    }

    /// <summary>
    /// A rating of one deal never counts as the other side's rating of another deal between the same two collectors,
    /// whose id of the other kind is null too.
    /// </summary>
    [Fact]
    public async Task GetUserRatingsAsync_WhenEachSideRatedADifferentDeal_ShowsNeither()
    {
        var db = CreateDbContext();
        var buyer = SeedUser(db, "Buyer");
        var seller = SeedUser(db, "Seller");
        var firstLot = SeedAuctionDeal(db, buyer: buyer, seller: seller);
        var secondLot = SeedAuctionDeal(db, buyer: buyer, seller: seller);
        SeedAuctionRating(db, firstLot, buyer.Id);
        SeedAuctionRating(db, secondLot, seller.Id);
        var firstOffer = SeedDeal(db, buyer: buyer, seller: seller);
        var secondOffer = SeedDeal(db, buyer: buyer, seller: seller);
        SeedRating(db, firstOffer.Offer, buyer.Id);
        SeedRating(db, secondOffer.Offer, seller.Id);
        var service = CreateService(db, Guid.NewGuid());

        Assert.Equal(0, (await service.GetUserRatingsAsync(seller.Id, 1, 10, CancellationToken.None)).Data!.Count);
        Assert.Equal(0, (await service.GetUserRatingsAsync(buyer.Id, 1, 10, CancellationToken.None)).Data!.Count);
    }

    [Fact]
    public async Task SummariesAsync_CountsAuctionDealsWithOffers()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var offer = SeedDeal(db, endedDaysAgo: 20, seller: seller);
        SeedRating(db, offer.Offer, offer.Buyer.Id, stars: 5);
        var lot = SeedAuctionDeal(db, endedDaysAgo: 20, seller: seller);
        SeedAuctionRating(db, lot, lot.Buyer.Id, stars: 2);

        var summaries = await DealRatingQueries.SummariesAsync(db, [seller.Id], DateTime.UtcNow, TimeSpan.FromDays(14), CancellationToken.None);

        Assert.Equal(2, summaries[seller.Id].Count);
        Assert.Equal(3.5, summaries[seller.Id].Average);
    }

    [Fact]
    public async Task OwnRatingsAsync_LeavesOutTheRatersAuctionRatings()
    {
        var db = CreateDbContext();
        var buyer = SeedUser(db, "Buyer");
        var offer = SeedDeal(db, buyer: buyer);
        SeedRating(db, offer.Offer, buyer.Id, stars: 5);
        var lot = SeedAuctionDeal(db, buyer: buyer);
        SeedAuctionRating(db, lot, buyer.Id, stars: 2);

        var byOffer = await DealRatingQueries.OwnRatingsAsync(db, buyer.Id, [offer.Offer.Id], DateTime.UtcNow, TimeSpan.FromDays(14), CancellationToken.None);
        var byDeal = await DealRatingQueries.OwnAuctionRatingsAsync(db, buyer.Id, [lot.Deal.Id], DateTime.UtcNow, TimeSpan.FromDays(14), CancellationToken.None);

        Assert.Equal(5, Assert.Single(byOffer).Value.Stars);
        Assert.Equal(2, Assert.Single(byDeal).Value.Stars);
    }

    #endregion

    #region DealRatingQueries

    [Fact]
    public async Task SummariesAsync_GivesEachCollectorTheirShownRatingsAndLeavesOutTheOthers()
    {
        var db = CreateDbContext();
        var rated = SeedUser(db, "Rated");
        var hiddenOnly = SeedUser(db, "Hidden only");
        var unrated = SeedUser(db, "Unrated");
        foreach (var stars in new[] { 5, 4, 4 })
        {
            var deal = SeedDeal(db, endedDaysAgo: 20, seller: rated);
            SeedRating(db, deal.Offer, deal.Buyer.Id, stars: stars);
        }

        var open = SeedDeal(db, endedDaysAgo: 1, seller: hiddenOnly);
        SeedRating(db, open.Offer, open.Buyer.Id, stars: 1);

        var summaries = await DealRatingQueries.SummariesAsync(
            db, [rated.Id, hiddenOnly.Id, unrated.Id], DateTime.UtcNow, TimeSpan.FromDays(14), CancellationToken.None);

        Assert.Equal(4.3, summaries[rated.Id].Average);
        Assert.Equal(3, summaries[rated.Id].Count);
        Assert.False(summaries.ContainsKey(hiddenOnly.Id));
        Assert.False(summaries.ContainsKey(unrated.Id));
    }

    #endregion
}
