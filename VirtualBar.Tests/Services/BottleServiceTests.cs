using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Bottles;
using VirtualBar.Application.DTOs.ProductRequests;
using VirtualBar.Application.Interfaces;
using VirtualBar.Application.Options;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Decorators;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Tests.Services;

public sealed class BottleServiceTests
{
    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static ICurrentUser CreateCurrentUser(Guid userId, bool isAuthenticated = true)
    {
        var mock = new Mock<ICurrentUser>();
        mock.Setup(u => u.UserId).Returns(userId);
        mock.Setup(u => u.IsAuthenticated).Returns(isAuthenticated);
        return mock.Object;
    }

    private static IBottleService CreateBottleService(
        AppDbContext db,
        Guid currentUserId,
        INotificationService? notificationService = null,
        IBadgeService? badgeService = null,
        IProductRequestService? productRequestService = null,
        ILogger<BottleService>? logger = null,
        bool isAuthenticated = true)
    {
        var currentUser = CreateCurrentUser(currentUserId, isAuthenticated);
        var inner = new BottleService(
            db,
            currentUser,
            notificationService ?? Mock.Of<INotificationService>(),
            badgeService ?? Mock.Of<IBadgeService>(),
            productRequestService ?? Mock.Of<IProductRequestService>(),
            logger ?? Mock.Of<ILogger<BottleService>>(),
            Options.Create(new DealRatingOptions()));
        return new BottleValidationDecorator(inner, db, currentUser);
    }

    private static AppUser SeedUser(AppDbContext db, string displayName = "Test User")
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = $"{displayName}@example.com",
            Email = $"{displayName}@example.com",
            DisplayName = displayName
        };
        db.Users.Add(user);
        db.SaveChanges();
        return user;
    }

    private static Bottle SeedBottle(
        AppDbContext db,
        Guid userId,
        string name = "Lagavulin 16",
        bool isForSale = false,
        bool isDeleted = false,
        decimal? askingPrice = null,
        string? currency = null,
        Guid? distilleryId = null,
        int displayOrder = 0,
        DateTime? createdAt = null,
        SpiritCategory category = SpiritCategory.Whisky,
        Guid? productId = null,
        int quantity = 1,
        int? forSaleQuantity = null,
        bool withPhoto = false)
    {
        var bottle = new Bottle
        {
            UserId = userId,
            Name = name,
            DistilleryId = distilleryId,
            ProductId = productId,
            Category = category,
            Condition = BottleCondition.Sealed,
            Quantity = quantity,
            IsForSale = isForSale,
            // Mirrors the invariant ListForSaleAsync / UnlistFromSaleAsync maintain: a listing always
            // offers at least one bottle, an unlisted entry offers none.
            ForSaleQuantity = isForSale ? forSaleQuantity ?? quantity : 0,
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? DateTime.UtcNow : null,
            AskingPrice = askingPrice,
            Currency = currency,
            DisplayOrder = displayOrder
        };
        if (createdAt is not null)
            bottle.CreatedAt = createdAt.Value;
        // A sale needs a photo of the bottle (#237).
        if (withPhoto)
            bottle.Images.Add(new BottleImage { Url = "/uploads/bottles/photo.jpg", IsPrimary = true });
        db.Bottles.Add(bottle);
        db.SaveChanges();
        return bottle;
    }

    private static Distillery SeedDistillery(AppDbContext db, string name = "Lagavulin", bool isDeleted = false)
    {
        var distillery = new Distillery
        {
            Name = name,
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? DateTime.UtcNow : null
        };
        db.Distilleries.Add(distillery);
        db.SaveChanges();
        return distillery;
    }

    private static Product SeedProduct(
        AppDbContext db,
        string name = "Sherry Oak 12",
        SpiritCategory category = SpiritCategory.Whisky,
        string? producerName = null,
        int? age = null,
        int? volumeMl = null,
        bool isDeleted = false,
        int? vintageYear = null,
        Guid? distilleryId = null)
    {
        var product = new Product
        {
            Name = name,
            Brand = producerName,
            DistilleryId = distilleryId,
            Category = category,
            Age = age,
            VintageYear = vintageYear,
            VolumeMl = volumeMl,
            CanonicalKey = ProductKey.For(producerName, name, category, age, null, volumeMl),
            Origin = ProductOrigin.Seeded,
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? DateTime.UtcNow : null
        };
        db.Products.Add(product);
        db.SaveChanges();
        return product;
    }

    private static BottleReview SeedReview(
        AppDbContext db,
        Guid bottleId,
        int score,
        Guid? userId = null,
        bool isDeleted = false)
    {
        var review = new BottleReview
        {
            BottleId = bottleId,
            UserId = userId ?? Guid.NewGuid(),
            Score = score,
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? DateTime.UtcNow : null
        };
        db.BottleReviews.Add(review);
        db.SaveChanges();
        return review;
    }

    #region GetBottlesByUserAsync

    [Fact]
    public async Task GetBottlesByUserAsync_WhenUserIdEmpty_ReturnsFail()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());

        var result = await service.GetBottlesByUserAsync(Guid.Empty, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("User ID is required.", result.Error);
    }

    [Fact]
    public async Task GetBottlesByUserAsync_WhenNoBottles_ReturnsEmptyList()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottlesByUserAsync(user.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Data);
        Assert.Empty(result.Data);
    }

    [Fact]
    public async Task GetBottlesByUserAsync_DoesNotReturnDeletedBottles()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        SeedBottle(db, user.Id, "Visible");
        SeedBottle(db, user.Id, "Deleted", isDeleted: true);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottlesByUserAsync(user.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Single(result.Data!);
        Assert.Equal("Visible", result.Data![0].Name);
    }

    [Fact]
    public async Task GetBottlesByUserAsync_ReturnsOnlyRequestedUsersBottles()
    {
        var db = CreateDbContext();
        var userA = SeedUser(db, "User A");
        var userB = SeedUser(db, "User B");
        SeedBottle(db, userA.Id, "A Bottle");
        SeedBottle(db, userB.Id, "B Bottle");
        var service = CreateBottleService(db, userA.Id);

        var result = await service.GetBottlesByUserAsync(userA.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Single(result.Data!);
        Assert.Equal("A Bottle", result.Data![0].Name);
    }

    [Fact]
    public async Task GetBottlesByUserAsync_OrdersByDisplayOrderThenCreatedAtDescending()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        // Same DisplayOrder (0) → newer CreatedAt first; higher DisplayOrder sorts last.
        SeedBottle(db, user.Id, "OldZero", displayOrder: 0, createdAt: baseTime);
        SeedBottle(db, user.Id, "NewZero", displayOrder: 0, createdAt: baseTime.AddDays(2));
        SeedBottle(db, user.Id, "One", displayOrder: 1, createdAt: baseTime.AddDays(1));
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottlesByUserAsync(user.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(new[] { "NewZero", "OldZero", "One" }, result.Data!.Select(b => b.Name).ToArray());
    }

    [Fact]
    public async Task GetBottlesByUserAsync_WithCancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.GetBottlesByUserAsync(Guid.NewGuid(), cts.Token));
    }

    #endregion

    #region GetBottleByIdAsync

    [Fact]
    public async Task GetBottleByIdAsync_WhenNotFound_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());

        var result = await service.GetBottleByIdAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Bottle not found.", result.Error);
    }

    [Fact]
    public async Task GetBottleByIdAsync_WhenDeleted_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, isDeleted: true);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Bottle not found.", result.Error);
    }

    [Fact]
    public async Task GetBottleByIdAsync_WhenFound_ReturnsBottle()
    {
        var db = CreateDbContext();
        var user = SeedUser(db, "Collector");
        var bottle = SeedBottle(db, user.Id, "Ardbeg 10");
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Data);
        Assert.Equal(bottle.Id, result.Data.Id);
        Assert.Equal("Ardbeg 10", result.Data.Name);
        Assert.Equal("Collector", result.Data.UserDisplayName);
    }

    [Fact]
    public async Task GetBottleByIdAsync_ExcludesSoftDeletedImagesAndComments()
    {
        var db = CreateDbContext();
        var user = SeedUser(db, "Collector");
        var bottle = SeedBottle(db, user.Id, "Ardbeg 10");

        db.BottleImages.AddRange(
            new BottleImage { BottleId = bottle.Id, Url = "/uploads/bottles/live.jpg", IsPrimary = true, SortOrder = 0 },
            new BottleImage { BottleId = bottle.Id, Url = "/uploads/bottles/deleted.jpg", IsPrimary = false, SortOrder = 1, IsDeleted = true, DeletedAt = DateTime.UtcNow });
        db.BottleComments.AddRange(
            new BottleComment { BottleId = bottle.Id, UserId = user.Id, Content = "live" },
            new BottleComment { BottleId = bottle.Id, UserId = user.Id, Content = "gone", IsDeleted = true, DeletedAt = DateTime.UtcNow });
        db.SaveChanges();
        db.ChangeTracker.Clear(); // mirror a fresh per-request context so the filtered Include isn't bypassed by fixup

        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.True(result.Success);
        var image = Assert.Single(result.Data!.Images);
        Assert.Equal("/uploads/bottles/live.jpg", image.Url);
        Assert.Equal(1, result.Data.CommentsCount);
    }

    /// <summary>A bottle's photo carries every field, as the answer to its upload does (#256).</summary>
    [Fact]
    public async Task GetBottleByIdAsync_WhenTheBottleHasPhotos_ReturnsEveryFieldOfEachPhoto()
    {
        var db = CreateDbContext();
        var user = SeedUser(db, "Collector");
        var bottle = SeedBottle(db, user.Id, "Ardbeg 10");
        var cover = new BottleImage { BottleId = bottle.Id, Url = "/uploads/bottles/cover.jpg", IsPrimary = true, SortOrder = 1 };
        var other = new BottleImage { BottleId = bottle.Id, Url = "/uploads/bottles/other.jpg", IsPrimary = false, SortOrder = 2 };
        db.BottleImages.AddRange(cover, other);
        db.SaveChanges();
        db.ChangeTracker.Clear();

        var result = await CreateBottleService(db, user.Id).GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(2, result.Data!.Images.Count);
        Assert.Equivalent(new { cover.Id, cover.Url, IsPrimary = true, SortOrder = 1 }, result.Data.Images.Single(i => i.Id == cover.Id), strict: true);
        Assert.Equivalent(new { other.Id, other.Url, IsPrimary = false, SortOrder = 2 }, result.Data.Images.Single(i => i.Id == other.Id), strict: true);
    }

    [Fact]
    public async Task GetBottleByIdAsync_WithCancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.GetBottleByIdAsync(Guid.NewGuid(), cts.Token));
    }

    #endregion

    #region AddBottleAsync

    [Fact]
    public async Task AddBottleAsync_WhenNameEmpty_ReturnsFail()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        var request = new AddBottleRequest { Name = "" };

        var result = await service.AddBottleAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Name is required.", result.Error);
    }

    [Fact]
    public async Task AddBottleAsync_WhenNameWhitespace_ReturnsFail()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        var request = new AddBottleRequest { Name = "   " };

        var result = await service.AddBottleAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Name is required.", result.Error);
    }

    [Fact]
    public async Task AddBottleAsync_WhenDistilleryIdNotFound_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        var request = new AddBottleRequest { Name = "Valid", DistilleryId = Guid.NewGuid() };

        var result = await service.AddBottleAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Distillery not found.", result.Error);
    }

    [Fact]
    public async Task AddBottleAsync_WhenValid_ReturnsCreatedBottle()
    {
        var db = CreateDbContext();
        var userId = Guid.NewGuid();
        var service = CreateBottleService(db, userId);
        var request = new AddBottleRequest
        {
            Name = "Glenfiddich 18",
            Category = SpiritCategory.Whisky,
            Condition = BottleCondition.Sealed,
            IsLimited = true
        };

        var result = await service.AddBottleAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Data);
        Assert.Equal("Glenfiddich 18", result.Data.Name);
        Assert.Equal(userId, result.Data.UserId);
        Assert.True(result.Data.IsLimited);
        Assert.NotEqual(Guid.Empty, result.Data.Id);
    }

    [Fact]
    public async Task AddBottleAsync_WithCancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.AddBottleAsync(new AddBottleRequest { Name = "Valid" }, cts.Token));
    }

    #endregion

    #region UpdateBottleAsync

    [Fact]
    public async Task UpdateBottleAsync_WhenNameEmpty_ReturnsFail()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        var request = new UpdateBottleRequest { Name = "" };

        var result = await service.UpdateBottleAsync(Guid.NewGuid(), request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Name is required.", result.Error);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenNotFound_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        var request = new UpdateBottleRequest { Name = "Valid Name" };

        var result = await service.UpdateBottleAsync(Guid.NewGuid(), request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Bottle not found.", result.Error);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenForbidden_ReturnsForbidden()
    {
        var db = CreateDbContext();
        var owner = SeedUser(db);
        var bottle = SeedBottle(db, owner.Id);
        var service = CreateBottleService(db, Guid.NewGuid());
        var request = new UpdateBottleRequest { Name = "New Name" };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Forbidden.", result.Error);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenDistilleryIdNotFound_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, "Old Name");
        var service = CreateBottleService(db, user.Id);
        var request = new UpdateBottleRequest { Name = "New Name", DistilleryId = Guid.NewGuid() };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Distillery not found.", result.Error);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenDistilleryIdValid_LinksDistillery()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, "Old Name");
        var distillery = SeedDistillery(db, "Macallan");
        var service = CreateBottleService(db, user.Id);
        var request = new UpdateBottleRequest { Name = "New Name", DistilleryId = distillery.Id };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(distillery.Id, result.Data!.DistilleryId);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenValid_ReturnsUpdatedBottle()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, "Old Name");
        var service = CreateBottleService(db, user.Id);
        var request = new UpdateBottleRequest
        {
            Name = "New Name",
            Category = SpiritCategory.Rum,
            Condition = BottleCondition.Opened
        };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("New Name", result.Data!.Name);
        Assert.Equal(SpiritCategory.Rum, result.Data.Category);
        Assert.Equal(BottleCondition.Opened, result.Data.Condition);
    }

    [Fact]
    public async Task UpdateBottleAsync_WithCancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.UpdateBottleAsync(Guid.NewGuid(), new UpdateBottleRequest { Name = "Valid" }, cts.Token));
    }

    #endregion

    #region RemoveBottleAsync

    [Fact]
    public async Task RemoveBottleAsync_WhenNotFound_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());

        var result = await service.RemoveBottleAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Bottle not found.", result.Error);
    }

    [Fact]
    public async Task RemoveBottleAsync_WhenForbidden_ReturnsForbidden()
    {
        var db = CreateDbContext();
        var owner = SeedUser(db);
        var bottle = SeedBottle(db, owner.Id);
        var service = CreateBottleService(db, Guid.NewGuid());

        var result = await service.RemoveBottleAsync(bottle.Id, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Forbidden.", result.Error);
    }

    [Fact]
    public async Task RemoveBottleAsync_WhenValid_SoftDeletesBottle()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id);
        var service = CreateBottleService(db, user.Id);

        var result = await service.RemoveBottleAsync(bottle.Id, CancellationToken.None);

        Assert.True(result.Success);
        var dbBottle = await db.Bottles.FindAsync(bottle.Id);
        Assert.True(dbBottle!.IsDeleted);
        Assert.NotNull(dbBottle.DeletedAt);
    }

    [Fact]
    public async Task RemoveBottleAsync_WithCancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.RemoveBottleAsync(Guid.NewGuid(), cts.Token));
    }

    #endregion

    #region ReorderBottlesAsync

    [Fact]
    public async Task ReorderBottlesAsync_WhenBottleIdsEmpty_ReturnsFail()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateBottleService(db, user.Id);
        var request = new ReorderBottlesRequest { BottleIds = [] };

        var result = await service.ReorderBottlesAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Bottle IDs are required.", result.Error);
    }

    [Fact]
    public async Task ReorderBottlesAsync_WhenBottleIdsNull_ReturnsFail()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateBottleService(db, user.Id);
        var request = new ReorderBottlesRequest { BottleIds = null! };

        var result = await service.ReorderBottlesAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Bottle IDs are required.", result.Error);
    }

    [Fact]
    public async Task ReorderBottlesAsync_WhenBottleIdsContainDuplicates_ReturnsFail()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id);
        var service = CreateBottleService(db, user.Id);
        var request = new ReorderBottlesRequest { BottleIds = [bottle.Id, bottle.Id] };

        var result = await service.ReorderBottlesAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Bottle IDs must be unique.", result.Error);
    }

    [Fact]
    public async Task ReorderBottlesAsync_WhenBottleNotOwnedByUser_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var user = SeedUser(db, "Owner");
        var other = SeedUser(db, "Other");
        var ownBottle = SeedBottle(db, user.Id, "Mine");
        var foreignBottle = SeedBottle(db, other.Id, "Theirs");
        var service = CreateBottleService(db, user.Id);
        var request = new ReorderBottlesRequest { BottleIds = [ownBottle.Id, foreignBottle.Id] };

        var result = await service.ReorderBottlesAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Bottle not found.", result.Error);
    }

    [Fact]
    public async Task ReorderBottlesAsync_WhenDeletedBottleInRequest_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var deleted = SeedBottle(db, user.Id, "Gone", isDeleted: true);
        var service = CreateBottleService(db, user.Id);
        var request = new ReorderBottlesRequest { BottleIds = [deleted.Id] };

        var result = await service.ReorderBottlesAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Bottle not found.", result.Error);
    }

    [Fact]
    public async Task ReorderBottlesAsync_WhenAllBottlesInRequest_AssignsSequentialDisplayOrder()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var a = SeedBottle(db, user.Id, "A");
        var b = SeedBottle(db, user.Id, "B");
        var c = SeedBottle(db, user.Id, "C");
        // Distinctly old stamp so we can prove UpdatedAt is re-written.
        foreach (var seeded in new[] { a, b, c })
            seeded.UpdatedAt = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        db.SaveChanges();
        var service = CreateBottleService(db, user.Id);
        var before = DateTime.UtcNow;

        var result = await service.ReorderBottlesAsync(
            new ReorderBottlesRequest { BottleIds = [c.Id, a.Id, b.Id] }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(result.Data);
        var stored = await db.Bottles.ToDictionaryAsync(x => x.Id);
        Assert.Equal(0, stored[c.Id].DisplayOrder);
        Assert.Equal(1, stored[a.Id].DisplayOrder);
        Assert.Equal(2, stored[b.Id].DisplayOrder);
        Assert.True(stored[a.Id].UpdatedAt >= before);
        Assert.True(stored[b.Id].UpdatedAt >= before);
        Assert.True(stored[c.Id].UpdatedAt >= before);
    }

    [Fact]
    public async Task ReorderBottlesAsync_WhenSomeBottlesNotInRequest_AppendsThemByDisplayOrderThenNewestFirst()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var a = SeedBottle(db, user.Id, "A");
        var b = SeedBottle(db, user.Id, "B");
        // Two bottles left out of the request. Same DisplayOrder → tie broken by CreatedAt desc.
        var oldUnlisted = SeedBottle(db, user.Id, "OldUnlisted", displayOrder: 5, createdAt: baseTime);
        var newUnlisted = SeedBottle(db, user.Id, "NewUnlisted", displayOrder: 5, createdAt: baseTime.AddDays(1));
        var service = CreateBottleService(db, user.Id);

        var result = await service.ReorderBottlesAsync(
            new ReorderBottlesRequest { BottleIds = [b.Id, a.Id] }, CancellationToken.None);

        Assert.True(result.Success);
        var stored = await db.Bottles.ToDictionaryAsync(x => x.Id);
        Assert.Equal(0, stored[b.Id].DisplayOrder);
        Assert.Equal(1, stored[a.Id].DisplayOrder);
        // Unlisted appended after the listed ones: newer CreatedAt wins the DisplayOrder tie.
        Assert.Equal(2, stored[newUnlisted.Id].DisplayOrder);
        Assert.Equal(3, stored[oldUnlisted.Id].DisplayOrder);
    }

    [Fact]
    public async Task ReorderBottlesAsync_DoesNotTouchOtherUsersOrDeletedBottles()
    {
        var db = CreateDbContext();
        var user = SeedUser(db, "Owner");
        var other = SeedUser(db, "Other");
        var mine = SeedBottle(db, user.Id, "Mine");
        var foreign = SeedBottle(db, other.Id, "Theirs", displayOrder: 99);
        var deleted = SeedBottle(db, user.Id, "Deleted", isDeleted: true, displayOrder: 88);
        var untouched = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreign.UpdatedAt = untouched;
        deleted.UpdatedAt = untouched;
        db.SaveChanges();
        var service = CreateBottleService(db, user.Id);

        var result = await service.ReorderBottlesAsync(
            new ReorderBottlesRequest { BottleIds = [mine.Id] }, CancellationToken.None);

        Assert.True(result.Success);
        var stored = await db.Bottles.ToDictionaryAsync(x => x.Id);
        Assert.Equal(0, stored[mine.Id].DisplayOrder);
        Assert.Equal(99, stored[foreign.Id].DisplayOrder);
        Assert.Equal(untouched, stored[foreign.Id].UpdatedAt);
        Assert.Equal(88, stored[deleted.Id].DisplayOrder);
        Assert.Equal(untouched, stored[deleted.Id].UpdatedAt);
    }

    [Fact]
    public async Task ReorderBottlesAsync_WithCancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.ReorderBottlesAsync(
                new ReorderBottlesRequest { BottleIds = [Guid.NewGuid()] }, cts.Token));
    }

    #endregion

    #region ListForSaleAsync

    [Fact]
    public async Task ListForSaleAsync_WhenNotFound_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        var request = new ListForSaleRequest { AskingPrice = 100m, Currency = "USD" };

        var result = await service.ListForSaleAsync(Guid.NewGuid(), request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Bottle not found.", result.Error);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenForbidden_ReturnsForbidden()
    {
        var db = CreateDbContext();
        var owner = SeedUser(db);
        var bottle = SeedBottle(db, owner.Id, withPhoto: true);
        var service = CreateBottleService(db, Guid.NewGuid());
        var request = new ListForSaleRequest { AskingPrice = 100m, Currency = "USD" };

        var result = await service.ListForSaleAsync(bottle.Id, request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Forbidden.", result.Error);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenValid_SetsForSale()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, withPhoto: true);
        var service = CreateBottleService(db, user.Id);
        var request = new ListForSaleRequest { AskingPrice = 250m, Currency = "EUR" };

        var result = await service.ListForSaleAsync(bottle.Id, request, CancellationToken.None);

        Assert.True(result.Success);
        var dbBottle = await db.Bottles.FindAsync(bottle.Id);
        Assert.True(dbBottle!.IsForSale);
        Assert.Equal(250m, dbBottle.AskingPrice);
        Assert.Equal("EUR", dbBottle.Currency);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenAlreadyForSale_ReturnsConflict()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, isForSale: true, askingPrice: 100m, currency: "USD", withPhoto: true);
        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, user.Id, notificationMock.Object);
        var request = new ListForSaleRequest { AskingPrice = 250m, Currency = "EUR" };

        var result = await service.ListForSaleAsync(bottle.Id, request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal("Bottle is already listed for sale.", result.Error);

        // No re-stamp and, crucially, no fan-out re-notification.
        var dbBottle = await db.Bottles.FindAsync(bottle.Id);
        Assert.Equal(100m, dbBottle!.AskingPrice);
        notificationMock.Verify(n => n.CreateBulkAsync(
            It.IsAny<IEnumerable<Guid>>(), It.IsAny<NotificationType>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>A sale shows the bottle (#237): a bottle without a live photo is not listed, and nobody is told.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ListForSaleAsync_WhenTheBottleHasNoPhoto_ReturnsConflictPhotoRequired(bool withDeletedPhoto)
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id);
        if (withDeletedPhoto)
        {
            db.BottleImages.Add(new BottleImage
            {
                BottleId = bottle.Id, Url = "/uploads/bottles/gone.jpg", IsPrimary = true,
                IsDeleted = true, DeletedAt = DateTime.UtcNow,
            });
            db.SaveChanges();
        }
        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, user.Id, notificationMock.Object);
        var request = new ListForSaleRequest { AskingPrice = 250m, Currency = "EUR" };

        var result = await service.ListForSaleAsync(bottle.Id, request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(BottleErrorReasons.PhotoRequired, result.Reason);
        Assert.Equal(BottleValidationDecorator.PhotoRequiredMessage, result.Error);
        Assert.False((await db.Bottles.FindAsync(bottle.Id))!.IsForSale);
        notificationMock.Verify(n => n.CreateBulkAsync(
            It.IsAny<IEnumerable<Guid>>(), It.IsAny<NotificationType>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ListForSaleAsync_WithCancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.ListForSaleAsync(Guid.NewGuid(), new ListForSaleRequest { AskingPrice = 1m, Currency = "USD" }, cts.Token));
    }

    #endregion

    #region UnlistFromSaleAsync

    [Fact]
    public async Task UnlistFromSaleAsync_WhenNotFound_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());

        var result = await service.UnlistFromSaleAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Bottle not found.", result.Error);
    }

    [Fact]
    public async Task UnlistFromSaleAsync_WhenForbidden_ReturnsForbidden()
    {
        var db = CreateDbContext();
        var owner = SeedUser(db);
        var bottle = SeedBottle(db, owner.Id, isForSale: true);
        var service = CreateBottleService(db, Guid.NewGuid());

        var result = await service.UnlistFromSaleAsync(bottle.Id, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Forbidden.", result.Error);
    }

    [Fact]
    public async Task UnlistFromSaleAsync_WhenNotForSale_ReturnsFail()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, isForSale: false);
        var service = CreateBottleService(db, user.Id);

        var result = await service.UnlistFromSaleAsync(bottle.Id, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Bottle is not listed for sale.", result.Error);
    }

    [Fact]
    public async Task UnlistFromSaleAsync_WhenValid_RemovesListing()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, isForSale: true, askingPrice: 100m, currency: "USD");
        var service = CreateBottleService(db, user.Id);

        var result = await service.UnlistFromSaleAsync(bottle.Id, CancellationToken.None);

        Assert.True(result.Success);
        var dbBottle = await db.Bottles.FindAsync(bottle.Id);
        Assert.False(dbBottle!.IsForSale);
        Assert.Null(dbBottle.AskingPrice);
        Assert.Null(dbBottle.Currency);
    }

    [Fact]
    public async Task UnlistFromSaleAsync_WithCancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.UnlistFromSaleAsync(Guid.NewGuid(), cts.Token));
    }

    #endregion

    #region Follower notifications

    [Fact]
    public async Task AddBottleAsync_WhenUserHasFollowers_NotifiesFollowers()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var follower1 = SeedUser(db, "Follower1");
        var follower2 = SeedUser(db, "Follower2");
        db.UserFollows.AddRange(
            new UserFollow { FollowerId = follower1.Id, FollowedId = user.Id, FollowedAt = DateTime.UtcNow },
            new UserFollow { FollowerId = follower2.Id, FollowedId = user.Id, FollowedAt = DateTime.UtcNow });
        db.SaveChanges();

        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, user.Id, notificationMock.Object);

        await service.AddBottleAsync(new AddBottleRequest { Name = "Lagavulin 16", Category = SpiritCategory.Whisky, Condition = BottleCondition.Sealed }, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Contains(follower1.Id) && ids.Contains(follower2.Id)),
            NotificationType.NewBottleFromFollowing,
            It.IsAny<Guid?>(),
            "Lagavulin 16",
            CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenUserHasFollowers_NotifiesFollowers()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var follower = SeedUser(db, "Follower");
        db.UserFollows.Add(new UserFollow { FollowerId = follower.Id, FollowedId = user.Id, FollowedAt = DateTime.UtcNow });
        var bottle = SeedBottle(db, user.Id, "Glenfarclas 25", withPhoto: true);

        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, user.Id, notificationMock.Object);

        await service.ListForSaleAsync(bottle.Id, new ListForSaleRequest { AskingPrice = 500m, Currency = "USD" }, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Contains(follower.Id)),
            NotificationType.BottleListedForSale,
            bottle.Id,
            "Glenfarclas 25",
            CancellationToken.None), Times.Once);
    }


    /// <summary>
    /// The catalog's names often leave the brand out, so "16 Year Old" alone did not say whose bottle a follower's
    /// notification was about (#179). A bottle linked to a product is named with the product's brand.
    /// </summary>
    [Fact]
    public async Task AddBottleAsync_WhenBottleIsLinkedToABrandedProduct_NamesItWithTheBrand()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var follower = SeedUser(db, "Follower");
        db.UserFollows.Add(new UserFollow { FollowerId = follower.Id, FollowedId = user.Id, FollowedAt = DateTime.UtcNow });
        db.SaveChanges();
        var product = SeedProduct(db, "16 Year Old", producerName: "Lagavulin", age: 16);
        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, user.Id, notificationMock.Object);
        var request = new AddBottleRequest
        {
            Name = "16 Year Old",
            Category = SpiritCategory.Whisky,
            Condition = BottleCondition.Sealed,
            ProductId = product.Id
        };

        await service.AddBottleAsync(request, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Contains(follower.Id)),
            NotificationType.NewBottleFromFollowing,
            It.IsAny<Guid?>(),
            "Lagavulin · 16 Year Old",
            CancellationToken.None), Times.Once);
    }

    /// <summary>
    /// A wish match and a "listed for sale" read "16 Year Old" with no brand (#179). A bottle linked to a product is
    /// named with the product's brand in both.
    /// </summary>
    [Fact]
    public async Task ListForSaleAsync_WhenBottleIsLinkedToABrandedProduct_NamesItWithTheBrand()
    {
        var notificationMock = await ListLinkedBottleAsync(db =>
            SeedProduct(db, "16 Year Old", producerName: "Lagavulin"));

        VerifyListingNotificationsName(notificationMock, "Lagavulin · 16 Year Old");
    }

    /// <summary>A product with no brand of its own is named by its live distillery, as in the catalog (#179).</summary>
    [Fact]
    public async Task ListForSaleAsync_WhenProductHasNoBrand_NamesItWithTheDistillery()
    {
        var notificationMock = await ListLinkedBottleAsync(db =>
            SeedProduct(db, "16 Year Old", distilleryId: SeedDistillery(db, "Lagavulin").Id));

        VerifyListingNotificationsName(notificationMock, "Lagavulin · 16 Year Old");
    }

    /// <summary>A deleted distillery names nothing, so the bottle keeps its own name (#179).</summary>
    [Fact]
    public async Task ListForSaleAsync_WhenProductHasNoBrandAndItsDistilleryIsDeleted_KeepsTheBottleName()
    {
        var notificationMock = await ListLinkedBottleAsync(db =>
            SeedProduct(db, "16 Year Old", distilleryId: SeedDistillery(db, "Closed", isDeleted: true).Id));

        VerifyListingNotificationsName(notificationMock, "16 Year Old");
    }

    /// <summary>A product with neither a brand nor a distillery: the bottle keeps its own name (#179).</summary>
    [Fact]
    public async Task ListForSaleAsync_WhenProductHasNeitherBrandNorDistillery_KeepsTheBottleName()
    {
        var notificationMock = await ListLinkedBottleAsync(db => SeedProduct(db, "16 Year Old"));

        VerifyListingNotificationsName(notificationMock, "16 Year Old");
    }

    /// <summary>A product that left the catalog names nothing, so the bottle keeps its own name (#179).</summary>
    [Fact]
    public async Task ListForSaleAsync_WhenProductIsDeleted_KeepsTheBottleName()
    {
        var notificationMock = await ListLinkedBottleAsync(db =>
            SeedProduct(db, "16 Year Old", producerName: "Lagavulin", isDeleted: true));

        VerifyListingNotificationsName(notificationMock, "16 Year Old");
    }

    /// <summary>
    /// Some catalog names already start with the brand ("Aperol", "Roku Gin"): the notification does not say it twice
    /// (#179).
    /// </summary>
    [Fact]
    public async Task ListForSaleAsync_WhenNameStartsWithTheBrand_DoesNotRepeatIt()
    {
        var notificationMock = await ListLinkedBottleAsync(
            db => SeedProduct(db, "Roku Gin", SpiritCategory.Gin, producerName: "roku gin"),
            bottleName: "Roku Gin");

        VerifyListingNotificationsName(notificationMock, "Roku Gin");
    }

    /// <summary>
    /// Lists a bottle linked to the product <paramref name="seedProduct"/> seeds, with a follower and a wish for that
    /// product, and returns the notification mock.
    /// </summary>
    private static async Task<Mock<INotificationService>> ListLinkedBottleAsync(
        Func<AppDbContext, Product> seedProduct,
        string bottleName = "16 Year Old")
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var wisher = SeedUser(db, "Wisher");
        var product = seedProduct(db);
        var bottle = SeedBottle(db, seller.Id, bottleName, category: product.Category, productId: product.Id, withPhoto: true);
        db.UserFollows.Add(new UserFollow { FollowerId = wisher.Id, FollowedId = seller.Id, FollowedAt = DateTime.UtcNow });
        db.WishListItems.Add(new WishListItem { UserId = wisher.Id, ProductId = product.Id });
        db.SaveChanges();
        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, seller.Id, notificationMock.Object);

        var result = await service.ListForSaleAsync(
            bottle.Id,
            new ListForSaleRequest { AskingPrice = 500m, Currency = "USD" },
            CancellationToken.None);

        Assert.True(result.Success);
        return notificationMock;
    }

    /// <summary>
    /// Both notifications a listing sends, to followers and to wishers, name the bottle <paramref name="name"/>.
    /// </summary>
    private static void VerifyListingNotificationsName(Mock<INotificationService> notificationMock, string name)
    {
        foreach (var type in new[] { NotificationType.BottleListedForSale, NotificationType.WishListMatch })
        {
            notificationMock.Verify(n => n.CreateBulkAsync(
                It.Is<IEnumerable<Guid>>(ids => ids.Any()),
                type,
                It.IsAny<Guid?>(),
                name,
                CancellationToken.None), Times.Once);
        }
    }

    #endregion

    #region WishList notifications

    [Fact]
    public async Task ListForSaleAsync_WhenMatchingWishListItem_NotifiesWishListOwner()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var wisher = SeedUser(db, "Wisher");
        var lagavulin = SeedDistillery(db, "Lagavulin");
        var bottle = SeedBottle(db, seller.Id, "Lagavulin 16", distilleryId: lagavulin.Id, withPhoto: true);
        db.WishListItems.Add(new WishListItem
        {
            UserId = wisher.Id,
            DistilleryId = lagavulin.Id,
            Category = SpiritCategory.Whisky
        });
        db.SaveChanges();

        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, seller.Id, notificationMock.Object);

        await service.ListForSaleAsync(bottle.Id, new ListForSaleRequest { AskingPrice = 500m, Currency = "USD" }, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Contains(wisher.Id)),
            NotificationType.WishListMatch,
            bottle.Id,
            "Lagavulin 16",
            CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenNoMatchingWishList_DoesNotNotifyForWishList()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var wisher = SeedUser(db, "Wisher");
        var lagavulin = SeedDistillery(db, "Lagavulin");
        var macallan = SeedDistillery(db, "Macallan");
        var bottle = SeedBottle(db, seller.Id, "Lagavulin 16", distilleryId: lagavulin.Id, withPhoto: true);
        db.WishListItems.Add(new WishListItem
        {
            UserId = wisher.Id,
            DistilleryId = macallan.Id,
            Category = SpiritCategory.Whisky
        });
        db.SaveChanges();

        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, seller.Id, notificationMock.Object);

        await service.ListForSaleAsync(bottle.Id, new ListForSaleRequest { AskingPrice = 500m, Currency = "USD" }, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => !ids.Any()),
            NotificationType.WishListMatch,
            bottle.Id,
            "Lagavulin 16",
            CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenWishListMatchesByCategoryOnly_Notifies()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var wisher = SeedUser(db, "Wisher");
        var bottle = SeedBottle(db, seller.Id, "Lagavulin 16", distilleryId: null, withPhoto: true);
        db.WishListItems.Add(new WishListItem
        {
            UserId = wisher.Id,
            DistilleryId = null,
            Category = SpiritCategory.Whisky
        });
        db.SaveChanges();

        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, seller.Id, notificationMock.Object);

        await service.ListForSaleAsync(bottle.Id, new ListForSaleRequest { AskingPrice = 500m, Currency = "USD" }, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Contains(wisher.Id)),
            NotificationType.WishListMatch,
            It.IsAny<Guid?>(),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenWishListMatchesByDistilleryOnly_Notifies()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var wisher = SeedUser(db, "Wisher");
        var lagavulin = SeedDistillery(db, "Lagavulin");
        var bottle = SeedBottle(db, seller.Id, "Lagavulin 16", distilleryId: lagavulin.Id, withPhoto: true);
        db.WishListItems.Add(new WishListItem
        {
            UserId = wisher.Id,
            DistilleryId = lagavulin.Id,
            Category = null
        });
        db.SaveChanges();

        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, seller.Id, notificationMock.Object);

        await service.ListForSaleAsync(bottle.Id, new ListForSaleRequest { AskingPrice = 500m, Currency = "USD" }, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Contains(wisher.Id)),
            NotificationType.WishListMatch,
            It.IsAny<Guid?>(),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenBottleDistilleryIsNullAndWishItemSpecifiesDistillery_DoesNotNotify()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var wisher = SeedUser(db, "Wisher");
        var lagavulin = SeedDistillery(db, "Lagavulin");
        var bottle = SeedBottle(db, seller.Id, "Lagavulin 16", distilleryId: null, withPhoto: true);
        db.WishListItems.Add(new WishListItem
        {
            UserId = wisher.Id,
            DistilleryId = lagavulin.Id,
            Category = SpiritCategory.Whisky
        });
        db.SaveChanges();

        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, seller.Id, notificationMock.Object);

        await service.ListForSaleAsync(bottle.Id, new ListForSaleRequest { AskingPrice = 500m, Currency = "USD" }, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Contains(wisher.Id)),
            NotificationType.WishListMatch,
            It.IsAny<Guid?>(),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenSellerHasMatchingWishListItem_DoesNotNotifySelf()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var lagavulin = SeedDistillery(db, "Lagavulin");
        var bottle = SeedBottle(db, seller.Id, "Lagavulin 16", distilleryId: lagavulin.Id, withPhoto: true);
        db.WishListItems.Add(new WishListItem
        {
            UserId = seller.Id,
            DistilleryId = lagavulin.Id,
            Category = SpiritCategory.Whisky
        });
        db.SaveChanges();

        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, seller.Id, notificationMock.Object);

        await service.ListForSaleAsync(bottle.Id, new ListForSaleRequest { AskingPrice = 500m, Currency = "USD" }, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Contains(seller.Id)),
            NotificationType.WishListMatch,
            It.IsAny<Guid?>(),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenSameUserHasTwoMatchingWishItems_NotifiesOnce()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var wisher = SeedUser(db, "Wisher");
        var lagavulin = SeedDistillery(db, "Lagavulin");
        var bottle = SeedBottle(db, seller.Id, "Lagavulin 16", distilleryId: lagavulin.Id, withPhoto: true);
        db.WishListItems.AddRange(
            new WishListItem
            {
                UserId = wisher.Id,
                DistilleryId = lagavulin.Id,
                Category = SpiritCategory.Whisky
            },
            new WishListItem
            {
                UserId = wisher.Id,
                DistilleryId = null,
                Category = SpiritCategory.Whisky
            });
        db.SaveChanges();

        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, seller.Id, notificationMock.Object);

        await service.ListForSaleAsync(bottle.Id, new ListForSaleRequest { AskingPrice = 500m, Currency = "USD" }, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Count(id => id == wisher.Id) == 1),
            NotificationType.WishListMatch,
            It.IsAny<Guid?>(),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenWishListTargetsTheLinkedProduct_Notifies()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var wisher = SeedUser(db, "Wisher");
        var lagavulin16 = SeedProduct(db, "Lagavulin 16", producerName: "Lagavulin", age: 16);
        var bottle = SeedBottle(db, seller.Id, "Lagavulin 16", productId: lagavulin16.Id, withPhoto: true);
        db.WishListItems.Add(new WishListItem { UserId = wisher.Id, ProductId = lagavulin16.Id });
        db.SaveChanges();

        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, seller.Id, notificationMock.Object);

        await service.ListForSaleAsync(bottle.Id, new ListForSaleRequest { AskingPrice = 500m, Currency = "USD" }, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Contains(wisher.Id)),
            NotificationType.WishListMatch,
            bottle.Id,
            "Lagavulin 16",
            CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenWishListTargetsAnotherProductOfTheSameDistillery_DoesNotNotify()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var wisher = SeedUser(db, "Wisher");
        var lagavulin = SeedDistillery(db, "Lagavulin");
        var lagavulin8 = SeedProduct(db, "Lagavulin 8", producerName: "Lagavulin", age: 8);
        var lagavulin16 = SeedProduct(db, "Lagavulin 16", producerName: "Lagavulin", age: 16);
        var bottle = SeedBottle(db, seller.Id, "Lagavulin 8", distilleryId: lagavulin.Id, productId: lagavulin8.Id, withPhoto: true);
        db.WishListItems.Add(new WishListItem
        {
            UserId = wisher.Id,
            DistilleryId = lagavulin.Id,
            Category = SpiritCategory.Whisky,
            ProductId = lagavulin16.Id
        });
        db.SaveChanges();

        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, seller.Id, notificationMock.Object);

        await service.ListForSaleAsync(bottle.Id, new ListForSaleRequest { AskingPrice = 500m, Currency = "USD" }, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Contains(wisher.Id)),
            NotificationType.WishListMatch,
            It.IsAny<Guid?>(),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenWishListTargetsProductAndBottleIsUnlinked_DoesNotNotify()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var wisher = SeedUser(db, "Wisher");
        var lagavulin16 = SeedProduct(db, "Lagavulin 16", producerName: "Lagavulin", age: 16);
        var bottle = SeedBottle(db, seller.Id, "Lagavulin 16", productId: null, withPhoto: true);
        db.WishListItems.Add(new WishListItem { UserId = wisher.Id, ProductId = lagavulin16.Id });
        db.SaveChanges();

        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, seller.Id, notificationMock.Object);

        await service.ListForSaleAsync(bottle.Id, new ListForSaleRequest { AskingPrice = 500m, Currency = "USD" }, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Contains(wisher.Id)),
            NotificationType.WishListMatch,
            It.IsAny<Guid?>(),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenWishListHasNoProductAndBottleIsLinked_StillNotifies()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var wisher = SeedUser(db, "Wisher");
        var lagavulin = SeedDistillery(db, "Lagavulin");
        var lagavulin16 = SeedProduct(db, "Lagavulin 16", producerName: "Lagavulin", age: 16);
        var bottle = SeedBottle(db, seller.Id, "Lagavulin 16", distilleryId: lagavulin.Id, productId: lagavulin16.Id, withPhoto: true);
        db.WishListItems.Add(new WishListItem { UserId = wisher.Id, DistilleryId = lagavulin.Id });
        db.SaveChanges();

        var notificationMock = new Mock<INotificationService>();
        var service = CreateBottleService(db, seller.Id, notificationMock.Object);

        await service.ListForSaleAsync(bottle.Id, new ListForSaleRequest { AskingPrice = 500m, Currency = "USD" }, CancellationToken.None);

        notificationMock.Verify(n => n.CreateBulkAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Contains(wisher.Id)),
            NotificationType.WishListMatch,
            It.IsAny<Guid?>(),
            It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    #endregion

    #region DistilleryName

    [Fact]
    public async Task GetBottlesByUserAsync_WhenBottleHasDistillery_ReturnsDistilleryName()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var distillery = SeedDistillery(db, "Macallan");
        SeedBottle(db, user.Id, "Macallan 18", distilleryId: distillery.Id);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottlesByUserAsync(user.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Single(result.Data!);
        Assert.Equal(distillery.Name, result.Data![0].DistilleryName);
    }

    [Fact]
    public async Task GetBottlesByUserAsync_WhenBottleHasNoDistillery_ReturnsNullDistilleryName()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        SeedBottle(db, user.Id, "No Distillery", distilleryId: null);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottlesByUserAsync(user.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Single(result.Data!);
        Assert.Null(result.Data![0].DistilleryName);
    }

    #endregion

    #region Marketplace search

    [Fact]
    public async Task GetMarketplaceAsync_WhenSearchMatchesDistilleryName_ReturnsBottle()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var distillery = SeedDistillery(db, "Macallan");
        var bottle = SeedBottle(db, user.Id, "Sherry Oak", isForSale: true, distilleryId: distillery.Id);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetMarketplaceAsync(new MarketplaceQuery { Search = "Macallan" }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Single(result.Data!);
        Assert.Equal(bottle.Id, result.Data![0].Id);
    }

    /// <summary>A deal rating of <paramref name="seller"/> as a seller whose window closed, so it shows (#128).</summary>
    private static void SeedShownSellerRating(AppDbContext db, AppUser seller, int stars)
    {
        var buyer = SeedUser(db, $"Buyer {Guid.NewGuid():N}");
        var sold = SeedBottle(db, seller.Id, "Sold bottle");
        var offer = new Offer
        {
            BottleId = sold.Id,
            BuyerId = buyer.Id,
            SellerId = seller.Id,
            OfferedPrice = 100m,
            Currency = "EUR",
            Status = OfferStatus.Accepted,
            CompletedAt = DateTime.UtcNow.AddDays(-20),
        };
        db.Offers.Add(offer);
        db.DealRatings.Add(new DealRating
        {
            OfferId = offer.Id,
            RaterId = buyer.Id,
            RatedUserId = seller.Id,
            RatedAs = DealRole.Seller,
            Stars = stars,
        });
        db.SaveChanges();
    }

    [Fact]
    public async Task GetMarketplaceAsync_GivesEachListingItsOwnersShownRatingsInShort()
    {
        var db = CreateDbContext();
        var rated = SeedUser(db, "Rated seller");
        var unrated = SeedUser(db, "New seller");
        SeedShownSellerRating(db, rated, 5);
        SeedShownSellerRating(db, rated, 4);
        var ratedListing = SeedBottle(db, rated.Id, "Ardbeg Uigeadail", isForSale: true);
        var unratedListing = SeedBottle(db, unrated.Id, "Lagavulin 16", isForSale: true);
        var service = CreateBottleService(db, Guid.NewGuid());

        var result = await service.GetMarketplaceAsync(new MarketplaceQuery(), CancellationToken.None);

        var ratedRating = result.Data!.Single(b => b.Id == ratedListing.Id).OwnerRating!;
        Assert.Equal(4.5, ratedRating.Average);
        Assert.Equal(2, ratedRating.Count);
        Assert.Null(result.Data!.Single(b => b.Id == unratedListing.Id).OwnerRating);
    }

    [Fact]
    public async Task GetMarketplaceAsync_WhenSearchDoesNotMatchDistilleryName_ReturnsEmpty()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var distillery = SeedDistillery(db, "Macallan");
        SeedBottle(db, user.Id, "Sherry Oak", isForSale: true, distilleryId: distillery.Id);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetMarketplaceAsync(new MarketplaceQuery { Search = "Glenfiddich" }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Empty(result.Data!);
    }

    [Fact]
    public async Task GetMarketplaceAsync_WhenCategoryFilterSet_ReturnsOnlyMatchingCategory()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        SeedBottle(db, user.Id, "Whisky bottle", isForSale: true, category: SpiritCategory.Whisky);
        SeedBottle(db, user.Id, "Rum bottle", isForSale: true, category: SpiritCategory.Rum);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetMarketplaceAsync(new MarketplaceQuery { Category = SpiritCategory.Rum }, CancellationToken.None);

        Assert.True(result.Success);
        var dto = Assert.Single(result.Data!);
        Assert.Equal("Rum bottle", dto.Name);
        Assert.Equal(SpiritCategory.Rum, dto.Category);
    }

    [Fact]
    public async Task GetMarketplaceAsync_WhenSortPriceAsc_OrdersByAskingPriceAscendingNullsFirst()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        SeedBottle(db, user.Id, "Mid", isForSale: true, askingPrice: 200m);
        SeedBottle(db, user.Id, "Low", isForSale: true, askingPrice: 100m);
        SeedBottle(db, user.Id, "High", isForSale: true, askingPrice: 300m);
        SeedBottle(db, user.Id, "NoPrice", isForSale: true, askingPrice: null);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetMarketplaceAsync(new MarketplaceQuery { Sort = "price_asc" }, CancellationToken.None);

        Assert.True(result.Success);
        // Ascending by nullable AskingPrice: null is the smallest, so the price-less bottle sorts first.
        Assert.Equal(new[] { "NoPrice", "Low", "Mid", "High" }, result.Data!.Select(b => b.Name).ToArray());
    }

    [Fact]
    public async Task GetMarketplaceAsync_WhenSortPriceDesc_OrdersByAskingPriceDescendingNullsLast()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        SeedBottle(db, user.Id, "Mid", isForSale: true, askingPrice: 200m);
        SeedBottle(db, user.Id, "Low", isForSale: true, askingPrice: 100m);
        SeedBottle(db, user.Id, "High", isForSale: true, askingPrice: 300m);
        SeedBottle(db, user.Id, "NoPrice", isForSale: true, askingPrice: null);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetMarketplaceAsync(new MarketplaceQuery { Sort = "price_desc" }, CancellationToken.None);

        Assert.True(result.Success);
        // Descending by nullable AskingPrice: null sorts last.
        Assert.Equal(new[] { "High", "Mid", "Low", "NoPrice" }, result.Data!.Select(b => b.Name).ToArray());
    }

    #endregion

    #region Review aggregates

    [Fact]
    public async Task GetBottlesByUserAsync_WhenBottleHasReviews_ReturnsRoundedAverageAndCount()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, "Reviewed");
        SeedReview(db, bottle.Id, 85);
        SeedReview(db, bottle.Id, 90);
        SeedReview(db, bottle.Id, 91);
        db.ChangeTracker.Clear();
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottlesByUserAsync(user.Id, CancellationToken.None);

        Assert.True(result.Success);
        var dto = Assert.Single(result.Data!);
        // 85 + 90 + 91 = 266 / 3 = 88.666… → 88.7
        Assert.Equal(88.7, dto.AverageScore);
        Assert.Equal(3, dto.ReviewsCount);
    }

    [Fact]
    public async Task GetBottlesByUserAsync_WhenBottleHasNoReviews_ReturnsNullAverageAndZeroCount()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        SeedBottle(db, user.Id, "Unreviewed");
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottlesByUserAsync(user.Id, CancellationToken.None);

        Assert.True(result.Success);
        var dto = Assert.Single(result.Data!);
        Assert.Null(dto.AverageScore);
        Assert.Equal(0, dto.ReviewsCount);
    }

    [Fact]
    public async Task GetBottlesByUserAsync_WhenReviewSoftDeleted_ExcludedFromAggregates()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, "Reviewed");
        SeedReview(db, bottle.Id, 80);
        SeedReview(db, bottle.Id, 100, isDeleted: true);
        db.ChangeTracker.Clear();
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottlesByUserAsync(user.Id, CancellationToken.None);

        Assert.True(result.Success);
        var dto = Assert.Single(result.Data!);
        Assert.Equal(80.0, dto.AverageScore);
        Assert.Equal(1, dto.ReviewsCount);
    }

    [Fact]
    public async Task GetBottleByIdAsync_WhenBottleHasReviews_ReturnsRoundedAverageAndCount()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, "Reviewed");
        SeedReview(db, bottle.Id, 85);
        SeedReview(db, bottle.Id, 90);
        SeedReview(db, bottle.Id, 91);
        db.ChangeTracker.Clear();
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(88.7, result.Data!.AverageScore);
        Assert.Equal(3, result.Data.ReviewsCount);
    }

    [Fact]
    public async Task GetBottleByIdAsync_WhenBottleHasNoReviews_ReturnsNullAverageAndZeroCount()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, "Unreviewed");
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.AverageScore);
        Assert.Equal(0, result.Data.ReviewsCount);
    }

    [Fact]
    public async Task GetBottleByIdAsync_WhenReviewSoftDeleted_ExcludedFromAggregates()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, "Reviewed");
        SeedReview(db, bottle.Id, 80);
        SeedReview(db, bottle.Id, 100, isDeleted: true);
        db.ChangeTracker.Clear();
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(80.0, result.Data!.AverageScore);
        Assert.Equal(1, result.Data.ReviewsCount);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenBottleHasReviews_ReturnsRoundedAverageAndCount()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, "Old Name");
        SeedReview(db, bottle.Id, 85);
        SeedReview(db, bottle.Id, 95);
        db.ChangeTracker.Clear();
        var service = CreateBottleService(db, user.Id);
        var request = new UpdateBottleRequest
        {
            Name = "New Name",
            Category = SpiritCategory.Whisky,
            Condition = BottleCondition.Sealed
        };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.True(result.Success);
        // (85 + 95) / 2 = 90 → non-null branch of the averageScore ternary.
        Assert.Equal(90.0, result.Data!.AverageScore);
        Assert.Equal(2, result.Data.ReviewsCount);
    }

    [Fact]
    public async Task GetMarketplaceAsync_WhenBottleHasReviews_ReturnsAverageAndCount()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, "For Sale", isForSale: true);
        SeedReview(db, bottle.Id, 80);
        SeedReview(db, bottle.Id, 90);
        db.ChangeTracker.Clear();
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetMarketplaceAsync(new MarketplaceQuery(), CancellationToken.None);

        Assert.True(result.Success);
        var dto = Assert.Single(result.Data!);
        // (80 + 90) / 2 = 85 → non-null branch of the marketplace averageScore ternary.
        Assert.Equal(85.0, dto.AverageScore);
        Assert.Equal(2, dto.ReviewsCount);
    }

    #endregion

    #region Badge triggers

    [Fact]
    public async Task AddBottleAsync_WhenValid_EvaluatesBottleAddedBadgeForCurrentUser()
    {
        var db = CreateDbContext();
        var userId = Guid.NewGuid();
        var badgeMock = new Mock<IBadgeService>();
        var service = CreateBottleService(db, userId, badgeService: badgeMock.Object);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Glenfiddich 18", Category = SpiritCategory.Whisky, Condition = BottleCondition.Sealed },
            CancellationToken.None);

        Assert.True(result.Success);
        badgeMock.Verify(b => b.EvaluateAsync(userId, BadgeTrigger.BottleAdded, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenValid_EvaluatesBottleListedBadgeForCurrentUser()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, withPhoto: true);
        var badgeMock = new Mock<IBadgeService>();
        var service = CreateBottleService(db, user.Id, badgeService: badgeMock.Object);

        var result = await service.ListForSaleAsync(
            bottle.Id, new ListForSaleRequest { AskingPrice = 250m, Currency = "EUR" }, CancellationToken.None);

        Assert.True(result.Success);
        badgeMock.Verify(b => b.EvaluateAsync(user.Id, BadgeTrigger.BottleListed, It.IsAny<CancellationToken>()), Times.Once);
    }

    #endregion

    #region Catalog linking

    [Fact]
    public async Task AddBottleAsync_WhenProductIdNotFound_ReturnsFail()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateBottleService(db, user.Id);
        var request = new AddBottleRequest { Name = "Sherry Oak 12", ProductId = Guid.NewGuid() };

        var result = await service.AddBottleAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Selected product does not exist.", result.Error);
    }

    [Fact]
    public async Task AddBottleAsync_WhenProductSoftDeleted_ReturnsFail()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, isDeleted: true);
        var service = CreateBottleService(db, user.Id);
        var request = new AddBottleRequest { Name = "Sherry Oak 12", ProductId = product.Id };

        var result = await service.AddBottleAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Selected product does not exist.", result.Error);
    }

    [Fact]
    public async Task AddBottleAsync_WhenProductIdValid_LinksProductAndFilesNoRequest()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Sherry Oak 12", age: 12, volumeMl: 700);
        var requestServiceMock = new Mock<IProductRequestService>();
        var service = CreateBottleService(db, user.Id, productRequestService: requestServiceMock.Object);
        var request = new AddBottleRequest
        {
            Name = "Something Completely Different",
            Category = SpiritCategory.Whisky,
            ProductId = product.Id
        };

        var result = await service.AddBottleAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(product.Id, result.Data!.ProductId);
        requestServiceMock.Verify(s => s.CreateAsync(
            It.IsAny<CreateProductRequestRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AddBottleAsync_WhenCanonicalKeyMatchesCatalog_AutoLinksAndFilesNoRequest()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Sherry Oak 12", age: 12, volumeMl: 700);
        var requestServiceMock = new Mock<IProductRequestService>();
        var service = CreateBottleService(db, user.Id, productRequestService: requestServiceMock.Object);
        var request = new AddBottleRequest
        {
            Name = "The Sherry Oak 12",
            Category = SpiritCategory.Whisky,
            Age = 12,
            VolumeMl = 700
        };

        var result = await service.AddBottleAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(product.Id, result.Data!.ProductId);
        requestServiceMock.Verify(s => s.CreateAsync(
            It.IsAny<CreateProductRequestRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AddBottleAsync_WhenDistilleryLinkedAndKeyMatches_AutoLinksProduct()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var distillery = SeedDistillery(db, "Macallan");
        var product = SeedProduct(db, name: "Sherry Oak 12", producerName: "Macallan", age: 12, volumeMl: 700);
        var service = CreateBottleService(db, user.Id);
        var request = new AddBottleRequest
        {
            Name = "Sherry Oak 12",
            DistilleryId = distillery.Id,
            Category = SpiritCategory.Whisky,
            Age = 12,
            VolumeMl = 700
        };

        var result = await service.AddBottleAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(product.Id, result.Data!.ProductId);
    }

    [Fact]
    public async Task AddBottleAsync_WhenCatalogProductSoftDeleted_DoesNotAutoLink()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        SeedProduct(db, name: "Sherry Oak 12", age: 12, volumeMl: 700, isDeleted: true);
        var service = CreateBottleService(db, user.Id);
        var request = new AddBottleRequest
        {
            Name = "Sherry Oak 12",
            Category = SpiritCategory.Whisky,
            Age = 12,
            VolumeMl = 700
        };

        var result = await service.AddBottleAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.ProductId);
    }

    [Fact]
    public async Task AddBottleAsync_WhenNoCatalogMatch_FilesRequestForTheNewBottle()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var distillery = SeedDistillery(db, "Macallan");
        CreateProductRequestRequest? captured = null;
        var requestServiceMock = new Mock<IProductRequestService>();
        requestServiceMock
            .Setup(s => s.CreateAsync(It.IsAny<CreateProductRequestRequest>(), It.IsAny<CancellationToken>()))
            .Callback<CreateProductRequestRequest, CancellationToken>((r, _) => captured = r)
            .ReturnsAsync(Result<ProductRequestDto>.Ok(new ProductRequestDto()));
        var service = CreateBottleService(db, user.Id, productRequestService: requestServiceMock.Object);
        var request = new AddBottleRequest
        {
            Name = "Unknown Single Cask",
            DistilleryId = distillery.Id,
            Category = SpiritCategory.Whisky,
            Age = 15,
            AbvPercent = 57.2,
            VolumeMl = 700,
            Country = "Scotland",
            Region = "Speyside"
        };

        var result = await service.AddBottleAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.ProductId);
        requestServiceMock.Verify(s => s.CreateAsync(
            It.IsAny<CreateProductRequestRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.NotNull(captured);
        Assert.Equal(result.Data.Id, captured!.SourceBottleId);
        Assert.Equal("Unknown Single Cask", captured.Name);
        Assert.Equal(distillery.Id, captured.DistilleryId);
        Assert.Equal(SpiritCategory.Whisky, captured.Category);
        Assert.Equal(15, captured.Age);
        Assert.Equal(57.2, captured.AbvPercent);
        Assert.Equal(700, captured.VolumeMl);
        Assert.Equal("Scotland", captured.Country);
        Assert.Equal("Speyside", captured.Region);
    }

    [Fact]
    public async Task AddBottleAsync_WhenProductRequestFails_StillReturnsSuccess()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var requestServiceMock = new Mock<IProductRequestService>();
        requestServiceMock
            .Setup(s => s.CreateAsync(It.IsAny<CreateProductRequestRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ProductRequestDto>.Conflict("This product has already been requested."));
        var service = CreateBottleService(db, user.Id, productRequestService: requestServiceMock.Object);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Unknown Single Cask", Category = SpiritCategory.Whisky },
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.ProductId);
        Assert.Equal(1, await db.Bottles.CountAsync());
    }

    [Fact]
    public async Task AddBottleAsync_WhenProductRequestThrows_StillReturnsSuccess()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var requestServiceMock = new Mock<IProductRequestService>();
        requestServiceMock
            .Setup(s => s.CreateAsync(It.IsAny<CreateProductRequestRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));
        var loggerMock = new Mock<ILogger<BottleService>>();
        var service = CreateBottleService(
            db, user.Id, productRequestService: requestServiceMock.Object, logger: loggerMock.Object);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Unknown Single Cask", Category = SpiritCategory.Whisky },
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(1, await db.Bottles.CountAsync());
        loggerMock.Verify(
            l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<InvalidOperationException>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenProductIdNotFound_ReturnsFail()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id);
        var service = CreateBottleService(db, user.Id);
        var request = new UpdateBottleRequest { Name = "New Name", ProductId = Guid.NewGuid() };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Selected product does not exist.", result.Error);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenProductIdValid_LinksProduct()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id);
        var product = SeedProduct(db);
        var requestServiceMock = new Mock<IProductRequestService>();
        var service = CreateBottleService(db, user.Id, productRequestService: requestServiceMock.Object);
        var request = new UpdateBottleRequest { Name = "New Name", ProductId = product.Id };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(product.Id, result.Data!.ProductId);
        requestServiceMock.Verify(s => s.CreateAsync(
            It.IsAny<CreateProductRequestRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenProductIdNull_UnlinksProduct()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db);
        var bottle = SeedBottle(db, user.Id, productId: product.Id);
        var service = CreateBottleService(db, user.Id);
        var request = new UpdateBottleRequest { Name = "New Name", ProductId = null };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.ProductId);

        var stored = await db.Bottles.AsNoTracking().SingleAsync(b => b.Id == bottle.Id);
        Assert.Null(stored.ProductId);
    }

    [Fact]
    public async Task GetBottlesByUserAsync_WhenBottleLinked_MapsProductId()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db);
        SeedBottle(db, user.Id, productId: product.Id);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottlesByUserAsync(user.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(product.Id, Assert.Single(result.Data!).ProductId);
    }

    [Fact]
    public async Task GetBottleByIdAsync_WhenBottleLinked_MapsProductId()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db);
        var bottle = SeedBottle(db, user.Id, productId: product.Id);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(product.Id, result.Data!.ProductId);
    }

    [Fact]
    public async Task GetMarketplaceAsync_WhenBottleLinked_MapsProductId()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db);
        SeedBottle(db, user.Id, isForSale: true, productId: product.Id);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetMarketplaceAsync(new MarketplaceQuery(), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(product.Id, Assert.Single(result.Data!).ProductId);
    }

    /// <summary>The marketplace card names a linked bottle with its product's brand (#205).</summary>
    [Fact]
    public async Task GetMarketplaceAsync_WhenBottleLinkedToProductWithBrand_MapsTheBrand()
    {
        var db = CreateDbContext();
        var distillery = SeedDistillery(db, "Balmenach");
        var product = SeedProduct(db, "Small Batch", producerName: "Caorunn", distilleryId: distillery.Id);

        Assert.Equal("Caorunn", await MarketplaceBrandOfAsync(db, product.Id));
    }

    /// <summary>A product without a brand is named by its distillery, as the catalog does (#205).</summary>
    [Fact]
    public async Task GetMarketplaceAsync_WhenProductHasNoBrand_MapsItsDistilleryAsTheBrand()
    {
        var db = CreateDbContext();
        var distillery = SeedDistillery(db, "Lagavulin");
        var product = SeedProduct(db, "16 Year Old", distilleryId: distillery.Id);

        Assert.Equal("Lagavulin", await MarketplaceBrandOfAsync(db, product.Id));
    }

    [Fact]
    public async Task GetMarketplaceAsync_WhenProductHasNoBrandAndADeletedDistillery_MapsNoBrand()
    {
        var db = CreateDbContext();
        var distillery = SeedDistillery(db, "Closed Distillery", isDeleted: true);
        var product = SeedProduct(db, "25 Year Old", distilleryId: distillery.Id);

        Assert.Null(await MarketplaceBrandOfAsync(db, product.Id));
    }

    [Fact]
    public async Task GetMarketplaceAsync_WhenProductHasNeitherBrandNorDistillery_MapsNoBrand()
    {
        var db = CreateDbContext();
        var product = SeedProduct(db, "Blended Malt");

        Assert.Null(await MarketplaceBrandOfAsync(db, product.Id));
    }

    [Fact]
    public async Task GetMarketplaceAsync_WhenProductDeleted_MapsNoBrand()
    {
        var db = CreateDbContext();
        var product = SeedProduct(db, "Deleted Product", producerName: "Gone", isDeleted: true);

        Assert.Null(await MarketplaceBrandOfAsync(db, product.Id));
    }

    [Fact]
    public async Task GetMarketplaceAsync_WhenBottleNotLinked_MapsNoBrand()
    {
        var db = CreateDbContext();

        Assert.Null(await MarketplaceBrandOfAsync(db, productId: null));
    }

    /// <summary>
    /// The owner's bar and the bottle itself carry the brand too: the form that starts an auction shows with it the title
    /// an untitled lot will get (#259).
    /// </summary>
    [Fact]
    public async Task GetBottlesByUserAsync_WhenBottleLinkedToProductWithBrand_MapsTheBrand()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        SeedBottle(db, user.Id, productId: SeedProduct(db, "16 Year Old", producerName: "Lagavulin").Id);
        db.ChangeTracker.Clear();

        var result = await CreateBottleService(db, user.Id).GetBottlesByUserAsync(user.Id, CancellationToken.None);

        Assert.Equal("Lagavulin", Assert.Single(result.Data!).ProductBrand);
    }

    [Fact]
    public async Task GetBottleByIdAsync_WhenProductHasNoBrand_MapsItsDistilleryAsTheBrand()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, "16 Year Old", distilleryId: SeedDistillery(db, "Lagavulin").Id);
        var bottle = SeedBottle(db, user.Id, productId: product.Id);
        db.ChangeTracker.Clear();

        var result = await CreateBottleService(db, user.Id).GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.Equal("Lagavulin", result.Data!.ProductBrand);
    }

    /// <summary>The brand the marketplace gives the only listed bottle, linked to the product.</summary>
    private static async Task<string?> MarketplaceBrandOfAsync(AppDbContext db, Guid? productId)
    {
        var user = SeedUser(db);
        SeedBottle(db, user.Id, isForSale: true, productId: productId);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetMarketplaceAsync(new MarketplaceQuery(), CancellationToken.None);

        Assert.True(result.Success);
        return Assert.Single(result.Data!).ProductBrand;
    }

    #endregion

    #region Quantity

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100)]
    public async Task AddBottleAsync_WhenQuantityOutOfRange_ReturnsFail(int quantity)
    {
        var db = CreateDbContext();
        var service = CreateBottleService(db, Guid.NewGuid());
        var request = new AddBottleRequest { Name = "Valid", Quantity = quantity };

        var result = await service.AddBottleAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Quantity must be between 1 and 99.", result.Error);
    }

    [Fact]
    public async Task AddBottleAsync_WhenQuantityOmitted_DefaultsToOne()
    {
        var db = CreateDbContext();
        var userId = Guid.NewGuid();
        var service = CreateBottleService(db, userId);

        var result = await service.AddBottleAsync(new AddBottleRequest { Name = "Lagavulin 16" }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(1, result.Data!.Quantity);
        Assert.Equal(1, db.Bottles.Single().Quantity);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(99)]
    public async Task AddBottleAsync_WhenQuantityInRange_PersistsAndMapsQuantity(int quantity)
    {
        var db = CreateDbContext();
        var userId = Guid.NewGuid();
        var service = CreateBottleService(db, userId);
        var request = new AddBottleRequest { Name = "Lagavulin 16", Quantity = quantity };

        var result = await service.AddBottleAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(quantity, result.Data!.Quantity);
        Assert.Equal(quantity, db.Bottles.Single().Quantity);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100)]
    public async Task UpdateBottleAsync_WhenQuantityOutOfRange_ReturnsFail(int quantity)
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id);
        var service = CreateBottleService(db, user.Id);
        var request = new UpdateBottleRequest { Name = "Valid", Quantity = quantity };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Quantity must be between 1 and 99.", result.Error);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenQuantityChanged_PersistsNewQuantity()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, quantity: 2);
        var service = CreateBottleService(db, user.Id);
        var request = new UpdateBottleRequest { Name = bottle.Name, Quantity = 7 };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(7, result.Data!.Quantity);
        Assert.Equal(7, db.Bottles.Single().Quantity);
    }

    [Fact]
    public async Task GetBottlesByUserAsync_MapsQuantity()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        SeedBottle(db, user.Id, quantity: 4);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottlesByUserAsync(user.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(4, Assert.Single(result.Data!).Quantity);
    }

    [Fact]
    public async Task GetBottleByIdAsync_MapsQuantity()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, quantity: 3);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(3, result.Data!.Quantity);
    }

    [Fact]
    public async Task GetMarketplaceAsync_MapsQuantity()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        SeedBottle(db, user.Id, isForSale: true, quantity: 5);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetMarketplaceAsync(new MarketplaceQuery(), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(5, Assert.Single(result.Data!).Quantity);
    }

    #endregion

    #region Supported currencies (#98)

    [Theory]
    [InlineData("BGN")]
    [InlineData("CHF")]
    [InlineData("JPY")]
    [InlineData("")]
    [InlineData("EURO")]
    public async Task ListForSaleAsync_WhenCurrencyNotSupported_ReturnsFail(string currency)
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, withPhoto: true);
        var service = CreateBottleService(db, user.Id);
        var request = new ListForSaleRequest { AskingPrice = 100m, Currency = currency };

        var result = await service.ListForSaleAsync(bottle.Id, request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("Currency must be EUR, GBP or USD.", result.Error);
        Assert.False(db.Bottles.Single().IsForSale);
    }

    [Theory]
    [InlineData("EUR", "EUR")]
    [InlineData(" gbp ", "GBP")]
    [InlineData("usd", "USD")]
    public async Task ListForSaleAsync_WhenCurrencySupportedInAnyCase_StoresTheUpperCaseCode(string currency, string stored)
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, withPhoto: true);
        var service = CreateBottleService(db, user.Id);
        var request = new ListForSaleRequest { AskingPrice = 100m, Currency = currency };

        var result = await service.ListForSaleAsync(bottle.Id, request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(stored, db.Bottles.Single().Currency);
    }

    #endregion

    #region For-sale quantity

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(4)]
    public async Task ListForSaleAsync_WhenQuantityOutsideOwnedCount_ReturnsFail(int quantity)
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, quantity: 3, withPhoto: true);
        var service = CreateBottleService(db, user.Id);
        var request = new ListForSaleRequest { AskingPrice = 100m, Currency = "USD", Quantity = quantity };

        var result = await service.ListForSaleAsync(bottle.Id, request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("For sale quantity must be between 1 and 3.", result.Error);
        Assert.Equal(0, db.Bottles.Single().ForSaleQuantity);
        Assert.False(db.Bottles.Single().IsForSale);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ListForSaleAsync_WhenQuantityWithinOwnedCount_ListsThatMany(int quantity)
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, quantity: 3, withPhoto: true);
        var service = CreateBottleService(db, user.Id);
        var request = new ListForSaleRequest { AskingPrice = 100m, Currency = "USD", Quantity = quantity };

        var result = await service.ListForSaleAsync(bottle.Id, request, CancellationToken.None);

        Assert.True(result.Success);
        var stored = db.Bottles.Single();
        Assert.True(stored.IsForSale);
        Assert.Equal(quantity, stored.ForSaleQuantity);
        Assert.Equal(3, stored.Quantity);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenQuantityOmitted_ListsASingleBottle()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, quantity: 5, withPhoto: true);
        var service = CreateBottleService(db, user.Id);

        var result = await service.ListForSaleAsync(
            bottle.Id, new ListForSaleRequest { AskingPrice = 100m, Currency = "USD" }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(1, db.Bottles.Single().ForSaleQuantity);
    }

    [Fact]
    public async Task UnlistFromSaleAsync_ClearsForSaleQuantity()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, isForSale: true, quantity: 4, forSaleQuantity: 2);
        var service = CreateBottleService(db, user.Id);

        var result = await service.UnlistFromSaleAsync(bottle.Id, CancellationToken.None);

        Assert.True(result.Success);
        var stored = db.Bottles.Single();
        Assert.False(stored.IsForSale);
        Assert.Equal(0, stored.ForSaleQuantity);
        Assert.Equal(4, stored.Quantity);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenQuantityBelowListedCount_ReturnsConflict()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, isForSale: true, quantity: 3, forSaleQuantity: 3);
        var service = CreateBottleService(db, user.Id);
        var request = new UpdateBottleRequest { Name = bottle.Name, Quantity = 2 };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Quantity cannot drop below the 3 bottles listed for sale.", result.Error);
        Assert.Equal(3, db.Bottles.Single().Quantity);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenQuantityMatchesListedCount_Succeeds()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, isForSale: true, quantity: 5, forSaleQuantity: 2);
        var service = CreateBottleService(db, user.Id);
        var request = new UpdateBottleRequest { Name = bottle.Name, Quantity = 2 };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(2, result.Data!.Quantity);
        Assert.Equal(2, result.Data.ForSaleQuantity);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenBottleNotListed_QuantityIsFreeToDrop()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id, quantity: 5);
        var service = CreateBottleService(db, user.Id);
        var request = new UpdateBottleRequest { Name = bottle.Name, Quantity = 1 };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(1, result.Data!.Quantity);
    }

    [Fact]
    public async Task GetMarketplaceAsync_MapsForSaleQuantity()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        SeedBottle(db, user.Id, isForSale: true, quantity: 6, forSaleQuantity: 2);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetMarketplaceAsync(new MarketplaceQuery(), CancellationToken.None);

        Assert.True(result.Success);
        var line = Assert.Single(result.Data!);
        Assert.Equal(2, line.ForSaleQuantity);
        Assert.Equal(6, line.Quantity);
    }

    [Fact]
    public async Task GetBottlesByUserAsync_MapsForSaleQuantity()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        SeedBottle(db, user.Id, isForSale: true, quantity: 3, forSaleQuantity: 1);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottlesByUserAsync(user.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(1, Assert.Single(result.Data!).ForSaleQuantity);
    }

    #endregion

    #region Bottles reserved for a buyer (#130)

    private static Bottle Reserve(AppDbContext db, Bottle bottle, int reservedQuantity)
    {
        bottle.ReservedQuantity = reservedQuantity;
        db.SaveChanges();
        return bottle;
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenQuantityBelowListedAndReservedCount_ReturnsConflict()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = Reserve(db, SeedBottle(db, user.Id, isForSale: true, quantity: 4, forSaleQuantity: 2), 2);
        var service = CreateBottleService(db, user.Id);
        var request = new UpdateBottleRequest { Name = bottle.Name, Quantity = 3 };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal("Quantity cannot drop below the 4 bottles listed for sale or reserved for buyers.", result.Error);
        Assert.Equal(4, db.Bottles.Single().Quantity);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenQuantityCoversListedAndReservedCount_Succeeds()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = Reserve(db, SeedBottle(db, user.Id, quantity: 5), 2);
        var service = CreateBottleService(db, user.Id);
        var request = new UpdateBottleRequest { Name = bottle.Name, Quantity = 2 };

        var result = await service.UpdateBottleAsync(bottle.Id, request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(2, result.Data!.Quantity);
        Assert.Equal(2, result.Data.ReservedQuantity);
    }

    [Fact]
    public async Task RemoveBottleAsync_WhenABottleIsReservedForABuyer_ReturnsConflict()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = Reserve(db, SeedBottle(db, user.Id), 1);
        var service = CreateBottleService(db, user.Id);

        var result = await service.RemoveBottleAsync(bottle.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal("This bottle is reserved for a buyer. Cancel the deal before removing it.", result.Error);
        Assert.False(db.Bottles.Single().IsDeleted);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenEveryBottleIsReserved_ReturnsConflict()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = Reserve(db, SeedBottle(db, user.Id, quantity: 2, withPhoto: true), 2);
        var service = CreateBottleService(db, user.Id);
        var request = new ListForSaleRequest { AskingPrice = 100m, Currency = "EUR", Quantity = 1 };

        var result = await service.ListForSaleAsync(bottle.Id, request, CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal("Every bottle of this entry is reserved for a buyer.", result.Error);
        Assert.False(db.Bottles.Single().IsForSale);
    }

    [Fact]
    public async Task ListForSaleAsync_WhenQuantityExceedsTheFreeBottles_ReturnsFail()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = Reserve(db, SeedBottle(db, user.Id, quantity: 3, withPhoto: true), 1);
        var service = CreateBottleService(db, user.Id);
        var request = new ListForSaleRequest { AskingPrice = 100m, Currency = "EUR", Quantity = 3 };

        var result = await service.ListForSaleAsync(bottle.Id, request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("For sale quantity must be between 1 and 2.", result.Error);
    }

    [Fact]
    public async Task GetBottleByIdAsync_WhenTheBottleCameFromADeal_ReturnsItsSellerAndReservedCount()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var sold = SeedBottle(db, seller.Id);
        var offer = new Offer
        {
            BottleId = sold.Id, BuyerId = buyer.Id, SellerId = seller.Id, OfferedPrice = 100m, Currency = "EUR",
            Status = OfferStatus.Accepted
        };
        db.Offers.Add(offer);
        db.SaveChanges();
        var bought = SeedBottle(db, buyer.Id);
        bought.AcquiredFromOfferId = offer.Id;
        db.SaveChanges();
        var service = CreateBottleService(db, buyer.Id);

        var result = await service.GetBottleByIdAsync(bought.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(seller.Id, result.Data!.AcquiredFromUserId);
        Assert.Equal("Seller", result.Data.AcquiredFromDisplayName);
        Assert.Equal(0, result.Data.ReservedQuantity);
    }

    /// <summary>A bottle won at an auction names its seller as one bought through an offer does (#215).</summary>
    [Fact]
    public async Task GetBottleByIdAsync_WhenTheBottleCameFromAnAuction_ReturnsItsSeller()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Auction seller");
        var buyer = SeedUser(db, "Buyer");
        var auction = new Auction
        {
            SellerId = seller.Id, Title = "Lot", Currency = "EUR", StartingPrice = 100m, Status = AuctionStatus.Sold,
            StartsAt = DateTime.UtcNow.AddDays(-8), EndsAt = DateTime.UtcNow.AddDays(-1), TermsAcceptedAt = DateTime.UtcNow.AddDays(-8),
        };
        var deal = new AuctionDeal { Auction = auction, BuyerId = buyer.Id, Price = 100m, Status = AuctionDealStatus.Completed };
        db.AuctionDeals.Add(deal);
        db.SaveChanges();
        var bought = SeedBottle(db, buyer.Id);
        bought.AcquiredFromAuctionDealId = deal.Id;
        db.SaveChanges();
        var service = CreateBottleService(db, buyer.Id);

        var result = await service.GetBottleByIdAsync(bought.Id, CancellationToken.None);

        Assert.Equal(seller.Id, result.Data!.AcquiredFromUserId);
        Assert.Equal("Auction seller", result.Data.AcquiredFromDisplayName);
    }

    [Fact]
    public async Task GetBottleByIdAsync_WhenTheBottleWasAddedByHand_HasNoSeller()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id);
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.Null(result.Data!.AcquiredFromUserId);
        Assert.Null(result.Data.AcquiredFromDisplayName);
    }

    #endregion

    #region Asking price for visitors (#103)

    [Fact]
    public async Task GetBottlesByUserAsync_WhenLoggedIn_ReturnsAskingPriceAndCurrency()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db);
        SeedBottle(db, seller.Id, isForSale: true, askingPrice: 150m, currency: "EUR", quantity: 2, forSaleQuantity: 2);
        var service = CreateBottleService(db, Guid.NewGuid());

        var result = await service.GetBottlesByUserAsync(seller.Id, CancellationToken.None);

        var bottle = Assert.Single(result.Data!);
        Assert.Equal(150m, bottle.AskingPrice);
        Assert.Equal("EUR", bottle.Currency);
    }

    /// <summary>A visitor sees that a bottle on a public bar is for sale, but not its price (#103).</summary>
    [Fact]
    public async Task GetBottlesByUserAsync_WhenNotLoggedIn_HidesAskingPriceButKeepsForSale()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db);
        SeedBottle(db, seller.Id, isForSale: true, askingPrice: 150m, currency: "EUR", quantity: 2, forSaleQuantity: 2);
        var service = CreateBottleService(db, Guid.Empty, isAuthenticated: false);

        var result = await service.GetBottlesByUserAsync(seller.Id, CancellationToken.None);

        Assert.True(result.Success);
        var bottle = Assert.Single(result.Data!);
        Assert.Null(bottle.AskingPrice);
        Assert.Null(bottle.Currency);
        Assert.True(bottle.IsForSale);
        Assert.Equal(2, bottle.ForSaleQuantity);
    }

    [Fact]
    public async Task GetBottleByIdAsync_WhenLoggedIn_ReturnsAskingPriceAndCurrency()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db);
        var listed = SeedBottle(db, seller.Id, isForSale: true, askingPrice: 150m, currency: "GBP", forSaleQuantity: 1);
        var service = CreateBottleService(db, Guid.NewGuid());

        var result = await service.GetBottleByIdAsync(listed.Id, CancellationToken.None);

        Assert.Equal(150m, result.Data!.AskingPrice);
        Assert.Equal("GBP", result.Data.Currency);
    }

    /// <summary>A visitor who opens a listed bottle sees that it is for sale, but not its price (#103).</summary>
    [Fact]
    public async Task GetBottleByIdAsync_WhenNotLoggedIn_HidesAskingPriceButKeepsForSale()
    {
        var db = CreateDbContext();
        var seller = SeedUser(db);
        var listed = SeedBottle(db, seller.Id, isForSale: true, askingPrice: 150m, currency: "GBP", forSaleQuantity: 1);
        var service = CreateBottleService(db, Guid.Empty, isAuthenticated: false);

        var result = await service.GetBottleByIdAsync(listed.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.AskingPrice);
        Assert.Null(result.Data.Currency);
        Assert.True(result.Data.IsForSale);
        Assert.Equal(1, result.Data.ForSaleQuantity);
    }

    #endregion

    #region The seller of a bought bottle, for visitors (#261)

    /// <summary>A bottle in the buyer's bar that came through a completed deal: an accepted offer or a won auction.</summary>
    private static Bottle SeedBoughtBottle(AppDbContext db, AppUser seller, AppUser buyer, bool atAuction)
    {
        var bought = SeedBottle(db, buyer.Id);
        if (atAuction)
        {
            var auction = new Auction
            {
                SellerId = seller.Id, Title = "Lot", Currency = "EUR", StartingPrice = 100m, Status = AuctionStatus.Sold,
                StartsAt = DateTime.UtcNow.AddDays(-8), EndsAt = DateTime.UtcNow.AddDays(-1), TermsAcceptedAt = DateTime.UtcNow.AddDays(-8),
            };
            var deal = new AuctionDeal { Auction = auction, BuyerId = buyer.Id, Price = 100m, Status = AuctionDealStatus.Completed };
            db.AuctionDeals.Add(deal);
            bought.AcquiredFromAuctionDealId = deal.Id;
        }
        else
        {
            var offer = new Offer
            {
                BottleId = SeedBottle(db, seller.Id).Id, BuyerId = buyer.Id, SellerId = seller.Id, OfferedPrice = 100m,
                Currency = "EUR", Status = OfferStatus.Accepted
            };
            db.Offers.Add(offer);
            bought.AcquiredFromOfferId = offer.Id;
        }

        db.SaveChanges();
        db.ChangeTracker.Clear();
        return bought;
    }

    /// <summary>Who bought from whom is for logged-in collectors only, like the prices: a visitor gets no seller (#261).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetBottlesByUserAsync_WhenNotLoggedIn_HidesTheSellerOfABoughtBottle(bool atAuction)
    {
        var db = CreateDbContext();
        var buyer = SeedUser(db, "Buyer");
        var bought = SeedBoughtBottle(db, SeedUser(db, "Seller"), buyer, atAuction);
        var service = CreateBottleService(db, Guid.Empty, isAuthenticated: false);

        var result = await service.GetBottlesByUserAsync(buyer.Id, CancellationToken.None);

        Assert.True(result.Success);
        var bottle = Assert.Single(result.Data!);
        Assert.Equal(bought.Id, bottle.Id);
        Assert.Null(bottle.AcquiredFromUserId);
        Assert.Null(bottle.AcquiredFromDisplayName);
    }

    /// <summary>The same for a visitor who opens the one bottle (#261).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetBottleByIdAsync_WhenNotLoggedIn_HidesTheSellerOfABoughtBottle(bool atAuction)
    {
        var db = CreateDbContext();
        var bought = SeedBoughtBottle(db, SeedUser(db, "Seller"), SeedUser(db, "Buyer"), atAuction);
        var service = CreateBottleService(db, Guid.Empty, isAuthenticated: false);

        var result = await service.GetBottleByIdAsync(bought.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(bought.Id, result.Data!.Id);
        Assert.Null(result.Data.AcquiredFromUserId);
        Assert.Null(result.Data.AcquiredFromDisplayName);
    }

    /// <summary>Any logged-in collector sees the seller, not only the bottle's owner (#261).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetBottles_WhenAnotherCollectorIsLoggedIn_ReturnTheSellerOfABoughtBottle(bool atAuction)
    {
        var db = CreateDbContext();
        var seller = SeedUser(db, "Seller");
        var buyer = SeedUser(db, "Buyer");
        var bought = SeedBoughtBottle(db, seller, buyer, atAuction);
        var service = CreateBottleService(db, SeedUser(db, "Viewer").Id);

        var onTheBar = Assert.Single((await service.GetBottlesByUserAsync(buyer.Id, CancellationToken.None)).Data!);
        var opened = (await service.GetBottleByIdAsync(bought.Id, CancellationToken.None)).Data!;

        Assert.Equal((seller.Id, "Seller"), (onTheBar.AcquiredFromUserId, onTheBar.AcquiredFromDisplayName));
        Assert.Equal((seller.Id, "Seller"), (opened.AcquiredFromUserId, opened.AcquiredFromDisplayName));
    }

    #endregion

    #region AddBottleAsync — vintage (#59)

    /// <summary>A request-service mock that records what an unknown bottle files.</summary>
    private static (Mock<IProductRequestService> Mock, Func<CreateProductRequestRequest?> Captured) CapturingRequestService()
    {
        CreateProductRequestRequest? captured = null;
        var mock = new Mock<IProductRequestService>();
        mock.Setup(s => s.CreateAsync(It.IsAny<CreateProductRequestRequest>(), It.IsAny<CancellationToken>()))
            .Callback<CreateProductRequestRequest, CancellationToken>((r, _) => captured = r)
            .ReturnsAsync(Result<ProductRequestDto>.Ok(new ProductRequestDto()));
        return (mock, () => captured);
    }

    [Fact]
    public async Task AddBottleAsync_WhenThePickedProductHasAVintage_TheBottleTakesIt()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Millésime 1988", category: SpiritCategory.Cognac, vintageYear: 1988);
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Millésime 1988", Category = SpiritCategory.Cognac, ProductId = product.Id },
            CancellationToken.None);

        Assert.Equal(1988, result.Data!.VintageYear);
        Assert.Equal(1988, (await db.Bottles.AsNoTracking().SingleAsync()).VintageYear);
    }

    [Fact]
    public async Task AddBottleAsync_WhenTheCollectorGaveAnotherVintage_KeepsTheirs()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Millésime 1988", category: SpiritCategory.Cognac, vintageYear: 1988);
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest
            {
                Name = "Millésime 1988", Category = SpiritCategory.Cognac, ProductId = product.Id, VintageYear = 1983
            },
            CancellationToken.None);

        Assert.Equal(1983, result.Data!.VintageYear);
        Assert.Equal(product.Id, result.Data.ProductId);
    }

    [Fact]
    public async Task AddBottleAsync_WhenThePickedProductHasNoVintage_LeavesTheBottleWithout()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Sherry Oak 12", age: 12);
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Sherry Oak 12", Category = SpiritCategory.Whisky, ProductId = product.Id },
            CancellationToken.None);

        Assert.Null(result.Data!.VintageYear);
    }

    [Fact]
    public async Task AddBottleAsync_WhenTheAutoLinkedProductHasAVintage_TheBottleTakesIt()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Millésime 1988", category: SpiritCategory.Cognac, producerName: "Frapin",
            vintageYear: 1988);
        var distillery = SeedDistillery(db, "Frapin");
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Millésime 1988", Category = SpiritCategory.Cognac, DistilleryId = distillery.Id },
            CancellationToken.None);

        Assert.Equal(product.Id, result.Data!.ProductId);
        Assert.Equal(1988, result.Data.VintageYear);
    }

    [Fact]
    public async Task AddBottleAsync_WhenAnUnknownBottleNamesItsVintage_TheRequestCarriesIt()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var (requests, captured) = CapturingRequestService();
        var service = CreateBottleService(db, user.Id, productRequestService: requests.Object);

        await service.AddBottleAsync(
            new AddBottleRequest { Name = "Millésime 1983", Category = SpiritCategory.Cognac, VintageYear = 1983 },
            CancellationToken.None);

        Assert.Equal(1983, captured()!.VintageYear);
        Assert.Null(captured()!.ReleaseYear);
    }

    [Fact]
    public async Task AddBottleAsync_WhenAnUnknownBottlesVintageIsNotInItsName_TheRequestHasNoYear()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var (requests, captured) = CapturingRequestService();
        var service = CreateBottleService(db, user.Id, productRequestService: requests.Object);

        await service.AddBottleAsync(
            new AddBottleRequest { Name = "Single Cask", Category = SpiritCategory.Rum, VintageYear = 2005 },
            CancellationToken.None);

        Assert.Null(captured()!.VintageYear);
    }

    #endregion

    #region Barcode (#49)

    private const string Barcode = "5000267014203";

    private static void SeedProductBarcode(AppDbContext db, Product product, string barcode = Barcode)
    {
        db.ProductBarcodes.Add(new ProductBarcode { ProductId = product.Id, Barcode = barcode, AddedByUserId = Guid.NewGuid() });
        db.SaveChanges();
    }

    [Fact]
    public async Task AddBottleAsync_WhenBarcodeGiven_KeepsItTrimmed()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Red Label", Barcode = $"  {Barcode}  " }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(Barcode, result.Data!.Barcode);
        Assert.Equal(Barcode, (await db.Bottles.SingleAsync()).Barcode);
    }

    [Fact]
    public async Task AddBottleAsync_WhenBarcodeBlank_StoresNone()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Red Label", Barcode = "   " }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.Barcode);
        Assert.Null((await db.Bottles.SingleAsync()).Barcode);
    }

    [Theory]
    [InlineData("50103140")]
    [InlineData("082184090466")]
    [InlineData("5000267014203")]
    [InlineData("15000267014200")]
    public async Task AddBottleAsync_WhenBarcodeIsEightToFourteenDigits_Succeeds(string barcode)
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Red Label", Barcode = barcode }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(barcode, result.Data!.Barcode);
    }

    [Theory]
    [InlineData("1234567")]
    [InlineData("123456789012345")]
    [InlineData("50002670142AB")]
    public async Task AddBottleAsync_WhenBarcodeNotEightToFourteenDigits_ReturnsFail(string barcode)
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Red Label", Barcode = barcode }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("Barcode must be 8 to 14 digits.", result.Error);
        Assert.Equal(0, await db.Bottles.CountAsync());
    }

    [Fact]
    public async Task AddBottleAsync_WhenPickedProductAndBarcode_RecordsTheBarcodeForTheProduct()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Red Label", producerName: "Johnnie Walker");
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Red Label", ProductId = product.Id, Barcode = Barcode }, CancellationToken.None);

        Assert.True(result.Success);
        var link = await db.ProductBarcodes.SingleAsync();
        Assert.Equal(product.Id, link.ProductId);
        Assert.Equal(Barcode, link.Barcode);
        Assert.Equal(user.Id, link.AddedByUserId);
    }

    [Fact]
    public async Task AddBottleAsync_WhenAutoLinkedAndBarcode_RecordsTheBarcodeForTheProduct()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Red Label");
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Red Label", Category = SpiritCategory.Whisky, Barcode = Barcode },
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(product.Id, result.Data!.ProductId);
        Assert.Equal(product.Id, (await db.ProductBarcodes.SingleAsync()).ProductId);
    }

    [Fact]
    public async Task AddBottleAsync_WhenTheProductAlreadyHasThatBarcodeFromACollector_RecordsNothingNew()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Red Label");
        SeedProductBarcode(db, product);
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Red Label", ProductId = product.Id, Barcode = Barcode }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(1, await db.ProductBarcodes.CountAsync());
    }

    [Fact]
    public async Task AddBottleAsync_WhenThePairIsKnownInAnotherForm_RecordsNothingNew()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Red Label");
        SeedProductBarcode(db, product, barcode: "0082184090466");
        db.ChangeTracker.Clear();
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Red Label", ProductId = product.Id, Barcode = "082184090466" },
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(1, await db.ProductBarcodes.CountAsync());
    }

    /// <summary>An admin removed this pair (#49): a collector saving the same bottle again must not bring it back.</summary>
    [Fact]
    public async Task AddBottleAsync_WhenAnAdminRemovedThePair_DoesNotRecordItAgain()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Red Label");
        db.ProductBarcodes.Add(new ProductBarcode
        {
            ProductId = product.Id, Barcode = Barcode, AddedByUserId = Guid.NewGuid(), IsDeleted = true,
            DeletedAt = DateTime.UtcNow
        });
        db.SaveChanges();
        db.ChangeTracker.Clear();
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Red Label", ProductId = product.Id, Barcode = Barcode }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.True((await db.ProductBarcodes.AsNoTracking().SingleAsync()).IsDeleted);
    }

    [Fact]
    public async Task AddBottleAsync_WhenAnotherProductHasThatBarcodeFromACollector_RecordsItForThisOneToo()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var other = SeedProduct(db, name: "Black Label");
        var product = SeedProduct(db, name: "Red Label");
        SeedProductBarcode(db, other);
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Red Label", ProductId = product.Id, Barcode = Barcode }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(2, await db.ProductBarcodes.CountAsync());
        Assert.True(await db.ProductBarcodes.AnyAsync(b => b.ProductId == product.Id && b.Barcode == Barcode));
    }

    [Fact]
    public async Task AddBottleAsync_WhenProductButNoBarcode_RecordsNothing()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Red Label");
        var service = CreateBottleService(db, user.Id);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Red Label", ProductId = product.Id }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(0, await db.ProductBarcodes.CountAsync());
    }

    [Fact]
    public async Task AddBottleAsync_WhenBarcodeButNotInTheCatalog_RecordsNothing_AndTheRequestCarriesTheBarcode()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var (requestService, captured) = CapturingRequestService();
        var service = CreateBottleService(db, user.Id, productRequestService: requestService.Object);

        var result = await service.AddBottleAsync(
            new AddBottleRequest { Name = "Unknown Single Cask", Barcode = $" {Barcode} " }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.ProductId);
        Assert.Equal(0, await db.ProductBarcodes.CountAsync());
        Assert.Equal(Barcode, captured()!.Barcode);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenBarcodeGiven_KeepsItTrimmed()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id);
        var service = CreateBottleService(db, user.Id);

        var result = await service.UpdateBottleAsync(
            bottle.Id, new UpdateBottleRequest { Name = bottle.Name, Barcode = $" {Barcode} " }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(Barcode, result.Data!.Barcode);
        Assert.Equal(Barcode, (await db.Bottles.SingleAsync()).Barcode);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenBarcodeNull_ClearsIt()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id);
        bottle.Barcode = Barcode;
        db.SaveChanges();
        var service = CreateBottleService(db, user.Id);

        var result = await service.UpdateBottleAsync(
            bottle.Id, new UpdateBottleRequest { Name = bottle.Name, Barcode = null }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.Barcode);
        Assert.Null((await db.Bottles.SingleAsync()).Barcode);
    }

    [Theory]
    [InlineData("1234567")]
    [InlineData("123456789012345")]
    [InlineData("50002670142AB")]
    public async Task UpdateBottleAsync_WhenBarcodeNotEightToFourteenDigits_ReturnsFail(string barcode)
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id);
        var service = CreateBottleService(db, user.Id);

        var result = await service.UpdateBottleAsync(
            bottle.Id, new UpdateBottleRequest { Name = bottle.Name, Barcode = barcode }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("Barcode must be 8 to 14 digits.", result.Error);
        Assert.Null((await db.Bottles.SingleAsync()).Barcode);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenLinkedAndBarcode_RecordsTheBarcodeForTheProduct()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Red Label");
        var bottle = SeedBottle(db, user.Id, name: "Red Label", productId: product.Id);
        var service = CreateBottleService(db, user.Id);

        var result = await service.UpdateBottleAsync(
            bottle.Id,
            new UpdateBottleRequest { Name = bottle.Name, ProductId = product.Id, Barcode = Barcode },
            CancellationToken.None);

        Assert.True(result.Success);
        var link = await db.ProductBarcodes.SingleAsync();
        Assert.Equal(product.Id, link.ProductId);
        Assert.Equal(Barcode, link.Barcode);
        Assert.Equal(user.Id, link.AddedByUserId);
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenThePairIsAlreadyKnown_RecordsNothingNew()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, name: "Red Label");
        SeedProductBarcode(db, product);
        var bottle = SeedBottle(db, user.Id, name: "Red Label", productId: product.Id);
        var service = CreateBottleService(db, user.Id);

        var result = await service.UpdateBottleAsync(
            bottle.Id,
            new UpdateBottleRequest { Name = bottle.Name, ProductId = product.Id, Barcode = Barcode },
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(1, await db.ProductBarcodes.CountAsync());
    }

    [Fact]
    public async Task UpdateBottleAsync_WhenBarcodeButUnlinked_RecordsNothing()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id);
        var service = CreateBottleService(db, user.Id);

        var result = await service.UpdateBottleAsync(
            bottle.Id, new UpdateBottleRequest { Name = bottle.Name, Barcode = Barcode }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(0, await db.ProductBarcodes.CountAsync());
    }

    [Fact]
    public async Task GetBottleByIdAsync_ReturnsTheBarcode()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var bottle = SeedBottle(db, user.Id);
        bottle.Barcode = Barcode;
        db.SaveChanges();
        var service = CreateBottleService(db, user.Id);

        var result = await service.GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(Barcode, result.Data!.Barcode);
    }

    #endregion

    #region The running auction of a bottle (#215)

    /// <summary>An auction of the owner's that holds one bottle of each entry of <paramref name="bottleIds"/>.</summary>
    private static Auction SeedAuction(
        AppDbContext db, Guid sellerId, AuctionStatus status = AuctionStatus.Active, bool isDeleted = false, params Guid[] bottleIds)
    {
        var auction = new Auction
        {
            SellerId = sellerId,
            Title = "Lot",
            Currency = "EUR",
            StartingPrice = 100m,
            StartsAt = DateTime.UtcNow.AddDays(-1),
            EndsAt = DateTime.UtcNow.AddDays(6),
            Status = status,
            TermsAcceptedAt = DateTime.UtcNow.AddDays(-1),
            IsDeleted = isDeleted,
            Items = bottleIds.Select((bottleId, position) => new AuctionItem { BottleId = bottleId, Quantity = 1, Position = position }).ToList(),
        };
        db.Auctions.Add(auction);
        db.SaveChanges();
        return auction;
    }

    [Fact]
    public async Task GetBottlesByUserAsync_GivesEachBottleItsRunningAuctionEvenForAVisitor()
    {
        var db = CreateDbContext();
        var owner = SeedUser(db);
        var running = SeedBottle(db, owner.Id, name: "Running", displayOrder: 0);
        var sold = SeedBottle(db, owner.Id, name: "Sold", displayOrder: 1);
        var cancelled = SeedBottle(db, owner.Id, name: "Cancelled", displayOrder: 2);
        var deleted = SeedBottle(db, owner.Id, name: "Deleted", displayOrder: 3);
        SeedBottle(db, owner.Id, name: "Never", displayOrder: 4);
        var auction = SeedAuction(db, owner.Id, bottleIds: running.Id);
        SeedAuction(db, owner.Id, AuctionStatus.Sold, bottleIds: sold.Id);
        SeedAuction(db, owner.Id, AuctionStatus.Cancelled, bottleIds: cancelled.Id);
        SeedAuction(db, owner.Id, isDeleted: true, bottleIds: deleted.Id);
        var service = CreateBottleService(db, Guid.Empty, isAuthenticated: false);

        var bottles = (await service.GetBottlesByUserAsync(owner.Id, CancellationToken.None)).Data!;

        Assert.Equal([auction.Id, null, null, null, null], bottles.Select(b => b.AuctionId));
    }

    [Fact]
    public async Task GetBottleByIdAsync_WhenTheBottleIsInARunningAuction_GivesItTheAuction()
    {
        var db = CreateDbContext();
        var owner = SeedUser(db);
        var bottle = SeedBottle(db, owner.Id, quantity: 2);
        var other = SeedBottle(db, owner.Id, name: "Other");
        var auction = SeedAuction(db, owner.Id, bottleIds: [bottle.Id, other.Id]);
        SeedAuction(db, owner.Id, bottleIds: bottle.Id);
        var service = CreateBottleService(db, owner.Id);

        var result = await service.GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.NotNull(result.Data!.AuctionId);
        Assert.Equal(auction.Id, (await service.GetBottleByIdAsync(other.Id, CancellationToken.None)).Data!.AuctionId);
    }

    [Fact]
    public async Task GetBottleByIdAsync_WhenTheBottleIsInNoAuction_HasNone()
    {
        var db = CreateDbContext();
        var owner = SeedUser(db);
        var bottle = SeedBottle(db, owner.Id);
        var service = CreateBottleService(db, owner.Id);

        var result = await service.GetBottleByIdAsync(bottle.Id, CancellationToken.None);

        Assert.Null(result.Data!.AuctionId);
    }

    [Fact]
    public async Task GetMarketplaceAsync_WhenAListedEntryHasBottlesInAnAuction_GivesItTheAuction()
    {
        var db = CreateDbContext();
        var owner = SeedUser(db, "Owner");
        var listed = SeedBottle(db, owner.Id, isForSale: true, askingPrice: 150m, currency: "EUR", quantity: 3, forSaleQuantity: 1);
        var auction = SeedAuction(db, owner.Id, bottleIds: listed.Id);
        var service = CreateBottleService(db, SeedUser(db, "Visitor").Id);

        var result = await service.GetMarketplaceAsync(new MarketplaceQuery(), CancellationToken.None);

        Assert.Equal(auction.Id, Assert.Single(result.Data!).AuctionId);
    }

    #endregion
}
