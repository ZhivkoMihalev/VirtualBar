using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Decorators;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Tests.Services;

public sealed class DistilleryServiceTests
{
    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static DistilleryService CreateService(AppDbContext db) => new(db);

    private static DistilleryValidationDecorator CreateDecorator(AppDbContext db)
    {
        var inner = new DistilleryService(db);
        return new DistilleryValidationDecorator(inner, db);
    }

    private static async Task<Distillery> SeedDistillery(
        AppDbContext db,
        string name = "Macallan",
        bool isDeleted = false,
        params SpiritCategory[] categories)
    {
        var distillery = new Distillery
        {
            Name = name,
            Country = "Scotland",
            Region = "Speyside",
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? DateTime.UtcNow : null,
            Categories = categories.Select(c => new DistilleryCategory { Category = c }).ToList()
        };
        db.Distilleries.Add(distillery);
        await db.SaveChangesAsync();
        return distillery;
    }

    #region Distillery page seed helpers

    private static AppUser SeedUser(AppDbContext db, string displayName = "Collector", string? avatarUrl = null)
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = $"{displayName}-{Guid.NewGuid():N}@example.com",
            Email = $"{displayName}-{Guid.NewGuid():N}@example.com",
            DisplayName = displayName,
            AvatarUrl = avatarUrl
        };
        db.Users.Add(user);
        db.SaveChanges();
        return user;
    }

    private static Product SeedProduct(AppDbContext db, Guid? distilleryId, bool isDeleted = false)
    {
        var product = new Product
        {
            Name = "Catalog product",
            DistilleryId = distilleryId,
            Category = SpiritCategory.Whisky,
            CanonicalKey = Guid.NewGuid().ToString(),
            Origin = ProductOrigin.Seeded,
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? DateTime.UtcNow : null
        };
        db.Products.Add(product);
        db.SaveChanges();
        return product;
    }

    private static Bottle SeedBottle(
        AppDbContext db,
        Guid? distilleryId,
        Guid userId,
        Guid? productId = null,
        int quantity = 1,
        bool isForSale = false,
        bool isDeleted = false)
    {
        var bottle = new Bottle
        {
            UserId = userId,
            DistilleryId = distilleryId,
            ProductId = productId,
            Name = "Bottle",
            Category = SpiritCategory.Whisky,
            Condition = BottleCondition.Sealed,
            Quantity = quantity,
            IsForSale = isForSale,
            ForSaleQuantity = isForSale ? 1 : 0,
            ForSaleAt = isForSale ? DateTime.UtcNow : null,
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? DateTime.UtcNow : null
        };
        db.Bottles.Add(bottle);
        db.SaveChanges();
        return bottle;
    }

    private static void SeedReview(
        AppDbContext db,
        Guid bottleId,
        Guid userId,
        int score = 90,
        bool isDeleted = false,
        IEnumerable<FlavorTag>? flavors = null)
    {
        db.BottleReviews.Add(new BottleReview
        {
            BottleId = bottleId,
            UserId = userId,
            Score = score,
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? DateTime.UtcNow : null,
            Flavors = (flavors ?? []).Select(f => new BottleReviewFlavor { Flavor = f }).ToList()
        });
        db.SaveChanges();
    }

    #endregion

    #region Decorator GetAllAsync

    [Fact]
    public async Task GetAllAsync_WhenCalled_DelegatesToInnerAndReturnsList()
    {
        var db = CreateDb();
        await SeedDistillery(db, "Ardbeg");
        var decorator = CreateDecorator(db);

        var result = await decorator.GetAllAsync(null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Single(result.Data!);
        Assert.Equal("Ardbeg", result.Data![0].Name);
    }

    [Fact]
    public async Task GetAllAsync_WithCancelledToken_Throws()
    {
        var db = CreateDb();
        var decorator = CreateDecorator(db);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.GetAllAsync(null, cts.Token));
    }

    #endregion

    #region Inner GetAllAsync

    [Fact]
    public async Task GetAllAsync_WhenNoDistilleries_ReturnsEmptyList()
    {
        var db = CreateDb();
        var service = CreateService(db);

        var result = await service.GetAllAsync(null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Data);
        Assert.Empty(result.Data);
    }

    [Fact]
    public async Task GetAllAsync_WhenHasDeleted_ExcludesDeleted()
    {
        var db = CreateDb();
        await SeedDistillery(db, "Visible");
        await SeedDistillery(db, "Deleted", isDeleted: true);
        var service = CreateService(db);

        var result = await service.GetAllAsync(null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Single(result.Data!);
        Assert.Equal("Visible", result.Data![0].Name);
    }

    [Fact]
    public async Task GetAllAsync_WhenHasDistilleries_ReturnsOrderedByName()
    {
        var db = CreateDb();
        await SeedDistillery(db, "Zilliken");
        await SeedDistillery(db, "Aberlour");
        await SeedDistillery(db, "Macallan");
        var service = CreateService(db);

        var result = await service.GetAllAsync(null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(3, result.Data!.Count);
        Assert.Equal("Aberlour", result.Data![0].Name);
        Assert.Equal("Macallan", result.Data![1].Name);
        Assert.Equal("Zilliken", result.Data![2].Name);
    }

    [Fact]
    public async Task GetAllAsync_WhenCategorySet_ReturnsOnlyDistilleriesMakingIt()
    {
        var db = CreateDb();
        await SeedDistillery(db, "Appleton", false, SpiritCategory.Rum);
        await SeedDistillery(db, "Bruichladdich", false, SpiritCategory.Whisky, SpiritCategory.Gin);
        await SeedDistillery(db, "Caorunn", false, SpiritCategory.Gin);
        var service = CreateService(db);

        var result = await service.GetAllAsync(SpiritCategory.Gin, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(new[] { "Bruichladdich", "Caorunn" }, result.Data!.Select(d => d.Name));
        Assert.Contains(SpiritCategory.Whisky, result.Data![0].Categories);
    }

    #endregion

    #region Decorator GetDistilleryAsync (#129)

    [Fact]
    public async Task GetDistilleryAsync_WithCancelledToken_Throws()
    {
        var decorator = CreateDecorator(CreateDb());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.GetDistilleryAsync(Guid.NewGuid(), cts.Token));
    }

    [Fact]
    public async Task GetDistilleryAsync_WhenDistilleryUnknown_ReturnsNotFound()
    {
        var db = CreateDb();
        await SeedDistillery(db, "Ardbeg");
        var decorator = CreateDecorator(db);

        var result = await decorator.GetDistilleryAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
        Assert.Equal("Distillery not found.", result.Error);
    }

    [Fact]
    public async Task GetDistilleryAsync_WhenDistilleryDeleted_ReturnsNotFound()
    {
        var db = CreateDb();
        var closed = await SeedDistillery(db, "Closed Distillery", isDeleted: true);
        var decorator = CreateDecorator(db);

        var result = await decorator.GetDistilleryAsync(closed.Id, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
    }

    [Fact]
    public async Task GetDistilleryAsync_WhenDistilleryExists_DelegatesToInner()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var decorator = CreateDecorator(db);

        var result = await decorator.GetDistilleryAsync(ardbeg.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("Ardbeg", result.Data!.Name);
    }

    #endregion

    #region Inner GetDistilleryAsync (#129)

    [Fact]
    public async Task GetDistilleryAsync_WhenNothingOfItExists_ReturnsTheDistilleryWithEmptyAggregates()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg", false, SpiritCategory.Gin, SpiritCategory.Whisky);
        var service = CreateService(db);

        var result = await service.GetDistilleryAsync(ardbeg.Id, CancellationToken.None);

        Assert.True(result.Success);
        var dto = result.Data!;
        Assert.Equal(ardbeg.Id, dto.Id);
        Assert.Equal("Ardbeg", dto.Name);
        Assert.Equal("Scotland", dto.Country);
        Assert.Equal("Speyside", dto.Region);
        // In enum order, whatever order the rows were added in.
        Assert.Equal(new[] { SpiritCategory.Whisky, SpiritCategory.Gin }, dto.Categories);
        Assert.Equal(0, dto.ProductsCount);
        Assert.Null(dto.AverageScore);
        Assert.Equal(0, dto.ReviewsCount);
        Assert.Empty(dto.TopFlavors);
        Assert.Equal(0, dto.OwnersCount);
        Assert.Empty(dto.Owners);
        Assert.Equal(0, dto.ListingsCount);
    }

    [Fact]
    public async Task GetDistilleryAsync_CountsOnlyItsLiveProducts()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var other = await SeedDistillery(db, "Lagavulin");
        SeedProduct(db, ardbeg.Id);
        SeedProduct(db, ardbeg.Id);
        SeedProduct(db, ardbeg.Id, isDeleted: true);
        SeedProduct(db, other.Id);
        SeedProduct(db, null);
        var service = CreateService(db);

        var result = await service.GetDistilleryAsync(ardbeg.Id, CancellationToken.None);

        Assert.Equal(2, result.Data!.ProductsCount);
    }

    [Fact]
    public async Task GetDistilleryAsync_AggregatesReviewsOfItsLiveBottles_LinkedOrTypedByHand()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var other = await SeedDistillery(db, "Lagavulin");
        var product = SeedProduct(db, ardbeg.Id);
        var alice = SeedUser(db, "Alice");
        var bob = SeedUser(db, "Bob");

        var linked = SeedBottle(db, ardbeg.Id, alice.Id, productId: product.Id);
        var typedByHand = SeedBottle(db, ardbeg.Id, bob.Id);
        var deletedBottle = SeedBottle(db, ardbeg.Id, bob.Id, isDeleted: true);
        var otherBottle = SeedBottle(db, other.Id, bob.Id);
        // Linked to the distillery's product, but the bottle itself names no distillery: not counted.
        var linkedWithoutDistillery = SeedBottle(db, null, bob.Id, productId: product.Id);

        SeedReview(db, linked.Id, alice.Id, score: 90, flavors: [FlavorTag.Smoky]);
        SeedReview(db, typedByHand.Id, bob.Id, score: 85, flavors: [FlavorTag.Smoky]);
        SeedReview(db, typedByHand.Id, alice.Id, score: 85);
        SeedReview(db, typedByHand.Id, SeedUser(db).Id, score: 1, isDeleted: true, flavors: [FlavorTag.Leather]);
        SeedReview(db, deletedBottle.Id, bob.Id, score: 1, flavors: [FlavorTag.Leather]);
        SeedReview(db, otherBottle.Id, bob.Id, score: 1, flavors: [FlavorTag.Leather]);
        SeedReview(db, linkedWithoutDistillery.Id, bob.Id, score: 1, flavors: [FlavorTag.Leather]);
        var service = CreateService(db);

        var result = await service.GetDistilleryAsync(ardbeg.Id, CancellationToken.None);

        Assert.Equal(3, result.Data!.ReviewsCount);
        Assert.Equal(86.7, result.Data.AverageScore);
        Assert.Equal(new[] { FlavorTag.Smoky }, result.Data.TopFlavors);
    }

    [Fact]
    public async Task GetDistilleryAsync_TopFlavors_RanksByCountThenEnumOrderAndKeepsThree()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var user = SeedUser(db);
        var first = SeedBottle(db, ardbeg.Id, user.Id);
        var second = SeedBottle(db, ardbeg.Id, user.Id);

        // Vanilla ×3; Peaty and Smoky ×2 (tie → enum order: Smoky before Peaty); Honey ×1 drops out.
        SeedReview(db, first.Id, user.Id, flavors: [FlavorTag.Vanilla, FlavorTag.Peaty, FlavorTag.Honey]);
        SeedReview(db, second.Id, user.Id, flavors: [FlavorTag.Vanilla, FlavorTag.Smoky, FlavorTag.Peaty]);
        SeedReview(db, second.Id, SeedUser(db).Id, flavors: [FlavorTag.Vanilla, FlavorTag.Smoky]);
        var service = CreateService(db);

        var result = await service.GetDistilleryAsync(ardbeg.Id, CancellationToken.None);

        Assert.Equal(new[] { FlavorTag.Vanilla, FlavorTag.Smoky, FlavorTag.Peaty }, result.Data!.TopFlavors);
    }

    [Fact]
    public async Task GetDistilleryAsync_RanksOwnersByPhysicalBottles()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var other = await SeedDistillery(db, "Lagavulin");
        var stacker = SeedUser(db, "Stacker", "/uploads/avatars/stacker.webp");
        var twoEntries = SeedUser(db, "Two Entries");
        var single = SeedUser(db, "Single");
        var gone = SeedUser(db, "Gone");

        SeedBottle(db, ardbeg.Id, stacker.Id, quantity: 3);
        SeedBottle(db, ardbeg.Id, twoEntries.Id);
        SeedBottle(db, ardbeg.Id, twoEntries.Id);
        SeedBottle(db, ardbeg.Id, single.Id);
        SeedBottle(db, ardbeg.Id, gone.Id, quantity: 5, isDeleted: true);
        SeedBottle(db, other.Id, gone.Id, quantity: 5);
        var service = CreateService(db);

        var result = await service.GetDistilleryAsync(ardbeg.Id, CancellationToken.None);

        Assert.Equal(3, result.Data!.OwnersCount);
        Assert.Equal(
            new[] { ("Stacker", 3), ("Two Entries", 2), ("Single", 1) },
            result.Data.Owners.Select(o => (o.DisplayName, o.BottleCount)).ToArray());
        Assert.Equal(stacker.Id, result.Data.Owners[0].UserId);
        Assert.Equal("/uploads/avatars/stacker.webp", result.Data.Owners[0].AvatarUrl);
    }

    [Fact]
    public async Task GetDistilleryAsync_WhenMoreThanTwentyOwners_ReturnsTheTopTwentyAndCountsAll()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        for (var i = 0; i < 21; i++)
            SeedBottle(db, ardbeg.Id, SeedUser(db, $"Collector {i:00}").Id, quantity: i == 20 ? 2 : 1);
        var service = CreateService(db);

        var result = await service.GetDistilleryAsync(ardbeg.Id, CancellationToken.None);

        Assert.Equal(21, result.Data!.OwnersCount);
        Assert.Equal(20, result.Data.Owners.Count);
        Assert.Equal("Collector 20", result.Data.Owners[0].DisplayName);
        Assert.DoesNotContain(result.Data.Owners, o => o.DisplayName == "Collector 19");
    }

    [Fact]
    public async Task GetDistilleryAsync_CountsItsLiveBottlesForSale()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var other = await SeedDistillery(db, "Lagavulin");
        var seller = SeedUser(db);
        SeedBottle(db, ardbeg.Id, seller.Id, isForSale: true);
        SeedBottle(db, ardbeg.Id, seller.Id, productId: SeedProduct(db, ardbeg.Id).Id, isForSale: true);
        SeedBottle(db, ardbeg.Id, seller.Id);
        SeedBottle(db, ardbeg.Id, seller.Id, isForSale: true, isDeleted: true);
        SeedBottle(db, other.Id, seller.Id, isForSale: true);
        var service = CreateService(db);

        var result = await service.GetDistilleryAsync(ardbeg.Id, CancellationToken.None);

        Assert.Equal(2, result.Data!.ListingsCount);
    }

    #endregion
}
