using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Distillery;
using VirtualBar.Application.Interfaces;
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

    /// <summary>A web root of its own under the temp folder, so photo files never meet another test's.</summary>
    private static string NewWebRoot() => Path.Combine(Path.GetTempPath(), "VirtualBarTests", Guid.NewGuid().ToString("N"));

    private static IWebHostEnvironment Env(string? webRoot, string? contentRoot = null)
    {
        var env = new Mock<IWebHostEnvironment>();
        // With a content root given and no web root, the server has no wwwroot yet: uploads go to <content root>/wwwroot.
        env.Setup(e => e.WebRootPath).Returns(contentRoot is null ? webRoot ?? NewWebRoot() : null!);
        env.Setup(e => e.ContentRootPath).Returns(contentRoot ?? Path.GetTempPath());
        return env.Object;
    }

    private static DistilleryService CreateService(AppDbContext db, string? webRoot = null) => new(db, Env(webRoot));

    private static DistilleryValidationDecorator CreateDecorator(
        AppDbContext db,
        bool isAdmin = false,
        string? webRoot = null,
        IDistilleryService? inner = null,
        ILogger<DistilleryValidationDecorator>? logger = null)
    {
        var currentUser = new Mock<ICurrentUser>();
        currentUser.Setup(u => u.IsAdmin).Returns(isAdmin);
        currentUser.Setup(u => u.IsAuthenticated).Returns(true);
        currentUser.Setup(u => u.UserId).Returns(Guid.NewGuid());
        return new DistilleryValidationDecorator(
            inner ?? new DistilleryService(db, Env(webRoot)),
            db,
            currentUser.Object,
            logger ?? NullLogger<DistilleryValidationDecorator>.Instance);
    }

    private static DistilleryValidationDecorator CreateAdminDecorator(AppDbContext db, string? webRoot = null) =>
        CreateDecorator(db, isAdmin: true, webRoot: webRoot);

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
            () => decorator.GetDistilleryAsync(Guid.NewGuid(), "bg", cts.Token));
    }

    [Fact]
    public async Task GetDistilleryAsync_WhenDistilleryUnknown_ReturnsNotFound()
    {
        var db = CreateDb();
        await SeedDistillery(db, "Ardbeg");
        var decorator = CreateDecorator(db);

        var result = await decorator.GetDistilleryAsync(Guid.NewGuid(), "bg", CancellationToken.None);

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

        var result = await decorator.GetDistilleryAsync(closed.Id, "bg", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
    }

    [Fact]
    public async Task GetDistilleryAsync_WhenDistilleryExists_DelegatesToInner()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var decorator = CreateDecorator(db);

        var result = await decorator.GetDistilleryAsync(ardbeg.Id, "bg", CancellationToken.None);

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

        var result = await service.GetDistilleryAsync(ardbeg.Id, "bg", CancellationToken.None);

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
        Assert.Null(dto.About);
        Assert.Null(dto.FoundedYear);
        Assert.Null(dto.WebsiteUrl);
        Assert.Empty(dto.Photos);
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

        var result = await service.GetDistilleryAsync(ardbeg.Id, "bg", CancellationToken.None);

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

        var result = await service.GetDistilleryAsync(ardbeg.Id, "bg", CancellationToken.None);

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

        var result = await service.GetDistilleryAsync(ardbeg.Id, "bg", CancellationToken.None);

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

        var result = await service.GetDistilleryAsync(ardbeg.Id, "bg", CancellationToken.None);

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

        var result = await service.GetDistilleryAsync(ardbeg.Id, "bg", CancellationToken.None);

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

        var result = await service.GetDistilleryAsync(ardbeg.Id, "bg", CancellationToken.None);

        Assert.Equal(2, result.Data!.ListingsCount);
    }

    #endregion

    #region Profile seed helpers (#142)

    private static void SeedTranslation(AppDbContext db, Guid distilleryId, string languageCode, string about)
    {
        db.DistilleryTranslations.Add(new DistilleryTranslation
        {
            DistilleryId = distilleryId,
            LanguageCode = languageCode,
            About = about
        });
        db.SaveChanges();
    }

    private static DistilleryPhoto SeedPhoto(
        AppDbContext db,
        Guid distilleryId,
        int sortOrder,
        bool isPrimary = false,
        bool isDeleted = false,
        string? url = null)
    {
        var photo = new DistilleryPhoto
        {
            DistilleryId = distilleryId,
            Url = url ?? $"/uploads/distilleries/{Guid.NewGuid():N}.png",
            SortOrder = sortOrder,
            IsPrimary = isPrimary,
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? DateTime.UtcNow : null
        };
        db.DistilleryPhotos.Add(photo);
        db.SaveChanges();
        return photo;
    }

    private static string FilePathOf(string webRoot, string url) =>
        Path.Combine(webRoot, url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Writes the photo's file under the web root, where the service keeps it.</summary>
    private static string WritePhotoFile(string webRoot, DistilleryPhoto photo)
    {
        var path = FilePathOf(webRoot, photo.Url);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static IFormFile CreateFormFile(string contentType = "image/png", long? length = null, string fileName = "photo.html")
    {
        var file = new Mock<IFormFile>();
        file.Setup(f => f.FileName).Returns(fileName);
        file.Setup(f => f.ContentType).Returns(contentType);
        file.Setup(f => f.Length).Returns(length ?? PngBytes.Length);
        file.Setup(f => f.CopyToAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Returns<Stream, CancellationToken>((stream, cancellationToken) => stream.WriteAsync(PngBytes, cancellationToken).AsTask());
        return file.Object;
    }

    private static UpdateDistilleryProfileRequest Profile(
        int? foundedYear = null,
        string? websiteUrl = null,
        params (string LanguageCode, string? About)[] translations) => new()
    {
        FoundedYear = foundedYear,
        WebsiteUrl = websiteUrl,
        Translations = translations
            .Select(t => new DistilleryTranslationDto { LanguageCode = t.LanguageCode, About = t.About! })
            .ToList()
    };

    #endregion

    #region GetDistilleryAsync — the profile (#142)

    [Fact]
    public async Task GetDistilleryAsync_ReturnsTheDescriptionInTheAskedLanguage_AndTheFacts()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        ardbeg.FoundedYear = 1815;
        ardbeg.WebsiteUrl = "https://www.ardbeg.com";
        db.SaveChanges();
        SeedTranslation(db, ardbeg.Id, "bg", "Дестилерия на Айла.");
        SeedTranslation(db, ardbeg.Id, "en", "An Islay distillery.");

        var result = await CreateService(db).GetDistilleryAsync(ardbeg.Id, "en", CancellationToken.None);

        Assert.Equal("An Islay distillery.", result.Data!.About);
        Assert.Equal(1815, result.Data.FoundedYear);
        Assert.Equal("https://www.ardbeg.com", result.Data.WebsiteUrl);
    }

    [Fact]
    public async Task GetDistilleryAsync_WhenTheLanguageHasNoText_FallsBackToBulgarian()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        SeedTranslation(db, ardbeg.Id, "bg", "Дестилерия на Айла.");

        var result = await CreateService(db).GetDistilleryAsync(ardbeg.Id, "en", CancellationToken.None);

        Assert.Equal("Дестилерия на Айла.", result.Data!.About);
    }

    [Fact]
    public async Task GetDistilleryAsync_WhenTheLanguageIsBlank_AsksForBulgarian()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        SeedTranslation(db, ardbeg.Id, "bg", "Дестилерия на Айла.");
        SeedTranslation(db, ardbeg.Id, "en", "An Islay distillery.");

        var result = await CreateDecorator(db).GetDistilleryAsync(ardbeg.Id, "  ", CancellationToken.None);

        Assert.Equal("Дестилерия на Айла.", result.Data!.About);
    }

    [Fact]
    public async Task GetDistilleryAsync_ReturnsTheLivePhotos_ThePrimaryFirst_ThenInGalleryOrder()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var other = await SeedDistillery(db, "Lagavulin");
        var third = SeedPhoto(db, ardbeg.Id, sortOrder: 2);
        var primary = SeedPhoto(db, ardbeg.Id, sortOrder: 3, isPrimary: true);
        var second = SeedPhoto(db, ardbeg.Id, sortOrder: 1);
        SeedPhoto(db, ardbeg.Id, sortOrder: 0, isDeleted: true);
        SeedPhoto(db, other.Id, sortOrder: 0, isPrimary: true);

        var result = await CreateService(db).GetDistilleryAsync(ardbeg.Id, "bg", CancellationToken.None);

        Assert.Equal(new[] { primary.Id, second.Id, third.Id }, result.Data!.Photos.Select(p => p.Id));
        Assert.True(result.Data.Photos[0].IsPrimary);
        Assert.Equal(primary.Url, result.Data.Photos[0].Url);
        Assert.Equal(3, result.Data.Photos[0].SortOrder);
    }

    #endregion

    #region GetProfileAsync (#142)

    [Fact]
    public async Task GetProfileAsync_WithCancelledToken_Throws()
    {
        var decorator = CreateAdminDecorator(CreateDb());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.GetProfileAsync(Guid.NewGuid(), cts.Token));
    }

    [Fact]
    public async Task GetProfileAsync_WhenNotAdmin_ReturnsForbidden()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");

        var result = await CreateDecorator(db).GetProfileAsync(ardbeg.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.ErrorCode);
    }

    [Fact]
    public async Task GetProfileAsync_WhenDistilleryUnknownOrDeleted_ReturnsNotFound()
    {
        var db = CreateDb();
        var closed = await SeedDistillery(db, "Closed", isDeleted: true);
        var decorator = CreateAdminDecorator(db);

        Assert.Equal(ErrorCode.NotFound, (await decorator.GetProfileAsync(Guid.NewGuid(), CancellationToken.None)).ErrorCode);
        Assert.Equal(ErrorCode.NotFound, (await decorator.GetProfileAsync(closed.Id, CancellationToken.None)).ErrorCode);
    }

    [Fact]
    public async Task GetProfileAsync_ReturnsEveryTranslation_BulgarianFirst_AndTheFacts()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        ardbeg.FoundedYear = 1815;
        ardbeg.WebsiteUrl = "https://www.ardbeg.com";
        db.SaveChanges();
        SeedTranslation(db, ardbeg.Id, "en", "An Islay distillery.");
        SeedTranslation(db, ardbeg.Id, "bg", "Дестилерия на Айла.");

        var result = await CreateAdminDecorator(db).GetProfileAsync(ardbeg.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(1815, result.Data!.FoundedYear);
        Assert.Equal("https://www.ardbeg.com", result.Data.WebsiteUrl);
        Assert.Equal(
            new[] { ("bg", "Дестилерия на Айла."), ("en", "An Islay distillery.") },
            result.Data.Translations.Select(t => (t.LanguageCode, t.About)));
    }

    #endregion

    #region UpdateProfileAsync — decorator (#142)

    [Fact]
    public async Task UpdateProfileAsync_WithCancelledToken_Throws()
    {
        var decorator = CreateAdminDecorator(CreateDb());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.UpdateProfileAsync(Guid.NewGuid(), Profile(), cts.Token));
    }

    [Fact]
    public async Task UpdateProfileAsync_WhenNotAdmin_ReturnsForbidden_AndChangesNothing()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");

        var result = await CreateDecorator(db).UpdateProfileAsync(
            ardbeg.Id, Profile(1815, null, ("bg", "Текст")), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.ErrorCode);
        Assert.Empty(db.DistilleryTranslations);
    }

    [Fact]
    public async Task UpdateProfileAsync_WhenDistilleryUnknownOrDeleted_ReturnsNotFound()
    {
        var db = CreateDb();
        var closed = await SeedDistillery(db, "Closed", isDeleted: true);
        var decorator = CreateAdminDecorator(db);

        Assert.Equal(ErrorCode.NotFound, (await decorator.UpdateProfileAsync(Guid.NewGuid(), Profile(), CancellationToken.None)).ErrorCode);
        Assert.Equal(ErrorCode.NotFound, (await decorator.UpdateProfileAsync(closed.Id, Profile(), CancellationToken.None)).ErrorCode);
    }

    public static TheoryData<UpdateDistilleryProfileRequest, string> InvalidProfiles => new()
    {
        { Profile(null, null, ("fr", "Texte")), "Only Bulgarian (bg) and English (en) descriptions are supported." },
        { Profile(null, null, ("bg", "Едно"), ("bg", "Две")), "Each language can be given only once." },
        { Profile(null, null, ("bg", new string('а', DistilleryProfileLimits.MaxAboutLength + 1))), "A description can be at most 10000 characters." },
        { Profile(null, null, ("en", "Only English")), "The Bulgarian description is required." },
        { Profile(null, null, ("bg", "   "), ("en", "Only English")), "The Bulgarian description is required." },
        { Profile(DistilleryProfileLimits.MinFoundedYear - 1), "The founding year must be between 1500 and this year." },
        { Profile(DateTime.UtcNow.Year + 1), "The founding year must be between 1500 and this year." },
        { Profile(null, "http://www.ardbeg.com"), "The website must be an https:// address." },
        { Profile(null, "javascript:alert(1)"), "The website must be an https:// address." },
        { Profile(null, "/distillery/ardbeg"), "The website must be an https:// address." },
        { Profile(null, "https://www.ardbeg.com/" + new string('a', DistilleryProfileLimits.MaxWebsiteUrlLength)), "The website must be an https:// address." },
    };

    [Theory]
    [MemberData(nameof(InvalidProfiles))]
    public async Task UpdateProfileAsync_WhenAFieldIsInvalid_ReturnsFail_AndChangesNothing(UpdateDistilleryProfileRequest request, string error)
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");

        var result = await CreateAdminDecorator(db).UpdateProfileAsync(ardbeg.Id, request, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal(error, result.Error);
        Assert.Empty(db.DistilleryTranslations);
    }

    [Fact]
    public async Task UpdateProfileAsync_AcceptsTheBoundaryYears()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var decorator = CreateAdminDecorator(db);

        Assert.True((await decorator.UpdateProfileAsync(ardbeg.Id, Profile(DistilleryProfileLimits.MinFoundedYear), CancellationToken.None)).Success);
        Assert.True((await decorator.UpdateProfileAsync(ardbeg.Id, Profile(DateTime.UtcNow.Year), CancellationToken.None)).Success);
    }

    [Fact]
    public async Task UpdateProfileAsync_TrimsTheText_DropsBlankDescriptions_AndClearsABlankWebsite()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        ardbeg.WebsiteUrl = "https://old.example.com";
        db.SaveChanges();

        var result = await CreateAdminDecorator(db).UpdateProfileAsync(
            ardbeg.Id,
            Profile(1815, "   ", ("bg", "  Дестилерия на Айла.  "), ("en", null)),
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.WebsiteUrl);
        var translation = Assert.Single(result.Data.Translations);
        Assert.Equal(("bg", "Дестилерия на Айла."), (translation.LanguageCode, translation.About));
        Assert.Null(db.Distilleries.AsNoTracking().Single(d => d.Id == ardbeg.Id).WebsiteUrl);
    }

    [Fact]
    public async Task UpdateProfileAsync_TrimsTheWebsite()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");

        var result = await CreateAdminDecorator(db).UpdateProfileAsync(
            ardbeg.Id, Profile(null, "  https://www.ardbeg.com  "), CancellationToken.None);

        Assert.Equal("https://www.ardbeg.com", result.Data!.WebsiteUrl);
    }

    [Fact]
    public async Task UpdateProfileAsync_WhenTheTranslationsAreNull_ClearsTheDescription()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        SeedTranslation(db, ardbeg.Id, "bg", "Стар текст.");

        var result = await CreateAdminDecorator(db).UpdateProfileAsync(
            ardbeg.Id, new UpdateDistilleryProfileRequest { Translations = null! }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Empty(result.Data!.Translations);
        Assert.Empty(db.DistilleryTranslations);
    }

    #endregion

    #region UpdateProfileAsync — service (#142)

    [Fact]
    public async Task UpdateProfileAsync_AddsNewTranslations_AndSetsTheFacts()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");

        var result = await CreateService(db).UpdateProfileAsync(
            ardbeg.Id,
            Profile(1815, "https://www.ardbeg.com", ("bg", "Дестилерия на Айла."), ("en", "An Islay distillery.")),
            CancellationToken.None);

        Assert.True(result.Success);
        var stored = db.Distilleries.AsNoTracking().Include(d => d.Translations).Single(d => d.Id == ardbeg.Id);
        Assert.Equal(1815, stored.FoundedYear);
        Assert.Equal("https://www.ardbeg.com", stored.WebsiteUrl);
        Assert.Equal(2, stored.Translations.Count);
        Assert.Equal(new[] { "bg", "en" }, result.Data!.Translations.Select(t => t.LanguageCode));
    }

    [Fact]
    public async Task UpdateProfileAsync_UpdatesAKeptLanguage_AndRemovesAnOmittedOne()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        SeedTranslation(db, ardbeg.Id, "bg", "Стар текст.");
        SeedTranslation(db, ardbeg.Id, "en", "Old text.");

        var result = await CreateService(db).UpdateProfileAsync(
            ardbeg.Id, Profile(null, null, ("bg", "Нов текст.")), CancellationToken.None);

        var translation = Assert.Single(db.DistilleryTranslations.AsNoTracking());
        Assert.Equal(("bg", "Нов текст."), (translation.LanguageCode, translation.About));
        Assert.Equal("Нов текст.", Assert.Single(result.Data!.Translations).About);
    }

    #endregion

    #region AddPhotoAsync (#142)

    [Fact]
    public async Task AddPhotoAsync_WithCancelledToken_Throws()
    {
        var decorator = CreateAdminDecorator(CreateDb());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.AddPhotoAsync(Guid.NewGuid(), CreateFormFile(), cts.Token));
    }

    [Fact]
    public async Task AddPhotoAsync_WhenNotAdmin_ReturnsForbidden()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");

        var result = await CreateDecorator(db).AddPhotoAsync(ardbeg.Id, CreateFormFile(), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.ErrorCode);
    }

    public static TheoryData<string?, long, string> InvalidFiles => new()
    {
        { null, 0, "No file provided." },
        { "image/png", 0, "No file provided." },
        { "image/png", DistilleryProfileLimits.MaxPhotoBytes + 1, "File must be under 10 MB." },
        { "image/svg+xml", 100, "Only JPEG, PNG and WebP images are allowed." },
    };

    [Theory]
    [MemberData(nameof(InvalidFiles))]
    public async Task AddPhotoAsync_WhenTheFileIsMissingTooBigOrNotAnImage_ReturnsFail(string? contentType, long length, string error)
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var file = contentType is null ? null! : CreateFormFile(contentType, length);

        var result = await CreateAdminDecorator(db).AddPhotoAsync(ardbeg.Id, file, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal(error, result.Error);
        Assert.Empty(db.DistilleryPhotos);
    }

    [Fact]
    public async Task AddPhotoAsync_WhenDistilleryUnknownOrDeleted_ReturnsNotFound()
    {
        var db = CreateDb();
        var closed = await SeedDistillery(db, "Closed", isDeleted: true);
        var decorator = CreateAdminDecorator(db);

        Assert.Equal(ErrorCode.NotFound, (await decorator.AddPhotoAsync(Guid.NewGuid(), CreateFormFile(), CancellationToken.None)).ErrorCode);
        Assert.Equal(ErrorCode.NotFound, (await decorator.AddPhotoAsync(closed.Id, CreateFormFile(), CancellationToken.None)).ErrorCode);
    }

    [Fact]
    public async Task AddPhotoAsync_WhenTheDistilleryHasTwentyLivePhotos_ReturnsFail()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        for (var i = 0; i < DistilleryProfileLimits.MaxPhotos; i++)
            SeedPhoto(db, ardbeg.Id, i, isPrimary: i == 0);
        SeedPhoto(db, ardbeg.Id, 99, isDeleted: true);

        var result = await CreateAdminDecorator(db).AddPhotoAsync(ardbeg.Id, CreateFormFile(), CancellationToken.None);

        Assert.Equal("A distillery can have at most 20 photos.", result.Error);
    }

    [Fact]
    public async Task AddPhotoAsync_WithNineteenLivePhotosAndDeletedOnes_AddsTheTwentieth()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        for (var i = 0; i < DistilleryProfileLimits.MaxPhotos - 1; i++)
            SeedPhoto(db, ardbeg.Id, i, isPrimary: i == 0);
        SeedPhoto(db, ardbeg.Id, 99, isDeleted: true);

        var result = await CreateAdminDecorator(db).AddPhotoAsync(ardbeg.Id, CreateFormFile(), CancellationToken.None);

        Assert.True(result.Success);
    }

    [Fact]
    public async Task AddPhotoAsync_SavesTheFileUnderTheDistilleryFolder_WithTheExtensionOfItsType_AsThePrimary()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var webRoot = NewWebRoot();

        // The file name claims .html: the stored extension comes from the checked content type, never from it.
        var result = await CreateAdminDecorator(db, webRoot).AddPhotoAsync(ardbeg.Id, CreateFormFile(), CancellationToken.None);

        Assert.True(result.Success);
        var photo = result.Data!;
        Assert.StartsWith("/uploads/distilleries/", photo.Url);
        Assert.EndsWith(".png", photo.Url);
        Assert.True(photo.IsPrimary);
        Assert.Equal(0, photo.SortOrder);
        Assert.Equal(PngBytes, await File.ReadAllBytesAsync(FilePathOf(webRoot, photo.Url)));
    }

    [Fact]
    public async Task AddPhotoAsync_WhenTheServerHasNoWebRoot_SavesUnderTheContentRootsWwwroot()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var contentRoot = NewWebRoot();
        var service = new DistilleryService(db, Env(webRoot: null, contentRoot: contentRoot));

        var result = await service.AddPhotoAsync(ardbeg.Id, CreateFormFile(), CancellationToken.None);

        Assert.True(File.Exists(FilePathOf(Path.Combine(contentRoot, "wwwroot"), result.Data!.Url)));
    }

    [Fact]
    public async Task AddPhotoAsync_AddsALaterPhotoLast_AfterTheHighestLiveOrder_AndNotAsPrimary()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        SeedPhoto(db, ardbeg.Id, 0, isPrimary: true);
        SeedPhoto(db, ardbeg.Id, 3);
        SeedPhoto(db, ardbeg.Id, 7, isDeleted: true);

        var result = await CreateService(db).AddPhotoAsync(ardbeg.Id, CreateFormFile("image/webp"), CancellationToken.None);

        Assert.False(result.Data!.IsPrimary);
        Assert.Equal(4, result.Data.SortOrder);
        Assert.EndsWith(".webp", result.Data.Url);
    }

    #endregion

    #region DeletePhotoAsync (#142)

    [Fact]
    public async Task DeletePhotoAsync_WithCancelledToken_Throws()
    {
        var decorator = CreateAdminDecorator(CreateDb());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.DeletePhotoAsync(Guid.NewGuid(), Guid.NewGuid(), cts.Token));
    }

    [Fact]
    public async Task DeletePhotoAsync_WhenNotAdmin_ReturnsForbidden_AndKeepsThePhoto()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var photo = SeedPhoto(db, ardbeg.Id, 0, isPrimary: true);

        var result = await CreateDecorator(db).DeletePhotoAsync(ardbeg.Id, photo.Id, CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.ErrorCode);
        Assert.False(db.DistilleryPhotos.AsNoTracking().Single().IsDeleted);
    }

    [Fact]
    public async Task DeletePhotoAsync_WhenThePhotoIsNotALivePhotoOfThisDistillery_ReturnsNotFound()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var other = await SeedDistillery(db, "Lagavulin");
        var closed = await SeedDistillery(db, "Closed", isDeleted: true);
        var othersPhoto = SeedPhoto(db, other.Id, 0, isPrimary: true);
        var deletedPhoto = SeedPhoto(db, ardbeg.Id, 0, isDeleted: true);
        var closedPhoto = SeedPhoto(db, closed.Id, 0, isPrimary: true);
        var decorator = CreateAdminDecorator(db);

        Assert.Equal(ErrorCode.NotFound, (await decorator.DeletePhotoAsync(ardbeg.Id, Guid.NewGuid(), CancellationToken.None)).ErrorCode);
        Assert.Equal(ErrorCode.NotFound, (await decorator.DeletePhotoAsync(ardbeg.Id, othersPhoto.Id, CancellationToken.None)).ErrorCode);
        Assert.Equal(ErrorCode.NotFound, (await decorator.DeletePhotoAsync(ardbeg.Id, deletedPhoto.Id, CancellationToken.None)).ErrorCode);
        Assert.Equal(ErrorCode.NotFound, (await decorator.DeletePhotoAsync(closed.Id, closedPhoto.Id, CancellationToken.None)).ErrorCode);
        Assert.False(db.DistilleryPhotos.AsNoTracking().Single(p => p.Id == othersPhoto.Id).IsDeleted);
    }

    [Fact]
    public async Task DeletePhotoAsync_WhenItIsThePrimary_MakesTheNextPhotoThePrimary_AndRemovesTheFile()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var webRoot = NewWebRoot();
        var primary = SeedPhoto(db, ardbeg.Id, 0, isPrimary: true);
        var later = SeedPhoto(db, ardbeg.Id, 5);
        var next = SeedPhoto(db, ardbeg.Id, 2);
        var file = WritePhotoFile(webRoot, primary);

        var result = await CreateAdminDecorator(db, webRoot).DeletePhotoAsync(ardbeg.Id, primary.Id, CancellationToken.None);

        Assert.True(result.Success);
        var photos = db.DistilleryPhotos.AsNoTracking().ToDictionary(p => p.Id);
        Assert.True(photos[primary.Id].IsDeleted);
        Assert.NotNull(photos[primary.Id].DeletedAt);
        Assert.False(photos[primary.Id].IsPrimary);
        Assert.True(photos[next.Id].IsPrimary);
        Assert.False(photos[later.Id].IsPrimary);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task DeletePhotoAsync_WhenItIsNotThePrimary_KeepsThePrimary()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var primary = SeedPhoto(db, ardbeg.Id, 0, isPrimary: true);
        var other = SeedPhoto(db, ardbeg.Id, 1);

        var result = await CreateService(db).DeletePhotoAsync(ardbeg.Id, other.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(db.DistilleryPhotos.AsNoTracking().Single(p => p.Id == primary.Id).IsPrimary);
    }

    [Fact]
    public async Task DeletePhotoAsync_WhenItIsTheLastPhoto_LeavesNoPrimary()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var only = SeedPhoto(db, ardbeg.Id, 0, isPrimary: true);

        var result = await CreateService(db).DeletePhotoAsync(ardbeg.Id, only.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.DoesNotContain(db.DistilleryPhotos.AsNoTracking(), p => p.IsPrimary);
    }

    [Fact]
    public async Task DeletePhotoAsync_WhenTheUrlIsNotInTheDistilleryFolder_TouchesNoFile()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var webRoot = NewWebRoot();
        var outside = SeedPhoto(db, ardbeg.Id, 0, isPrimary: true, url: "/uploads/bottles/shared.png");
        var file = WritePhotoFile(webRoot, outside);

        var result = await CreateService(db, webRoot).DeletePhotoAsync(ardbeg.Id, outside.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(File.Exists(file));
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task DeletePhotoAsync_WhenTheFileCannotBeRemoved_LogsIt_AndAnswersSuccess(Type exceptionType)
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var photo = SeedPhoto(db, ardbeg.Id, 0, isPrimary: true);
        var inner = new Mock<IDistilleryService>();
        inner.Setup(s => s.DeletePhotoAsync(ardbeg.Id, photo.Id, It.IsAny<CancellationToken>()))
            .ThrowsAsync((Exception)Activator.CreateInstance(exceptionType)!);
        var logger = new Mock<ILogger<DistilleryValidationDecorator>>();

        var result = await CreateDecorator(db, isAdmin: true, inner: inner.Object, logger: logger.Object)
            .DeletePhotoAsync(ardbeg.Id, photo.Id, CancellationToken.None);

        Assert.True(result.Success);
        logger.Verify(
            l => l.Log(LogLevel.Warning, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task DeletePhotoAsync_WhenAnotherErrorHappens_LetsItThrough()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var photo = SeedPhoto(db, ardbeg.Id, 0, isPrimary: true);
        var inner = new Mock<IDistilleryService>();
        inner.Setup(s => s.DeletePhotoAsync(ardbeg.Id, photo.Id, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Not a file problem."));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateDecorator(db, isAdmin: true, inner: inner.Object).DeletePhotoAsync(ardbeg.Id, photo.Id, CancellationToken.None));
    }

    #endregion

    #region ReorderPhotosAsync (#142)

    [Fact]
    public async Task ReorderPhotosAsync_WithCancelledToken_Throws()
    {
        var decorator = CreateAdminDecorator(CreateDb());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => decorator.ReorderPhotosAsync(Guid.NewGuid(), new ReorderDistilleryPhotosRequest(), cts.Token));
    }

    [Fact]
    public async Task ReorderPhotosAsync_WhenNotAdmin_ReturnsForbidden()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");

        var result = await CreateDecorator(db).ReorderPhotosAsync(ardbeg.Id, new ReorderDistilleryPhotosRequest(), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.ErrorCode);
    }

    [Fact]
    public async Task ReorderPhotosAsync_WhenDistilleryUnknownOrDeleted_ReturnsNotFound()
    {
        var db = CreateDb();
        var closed = await SeedDistillery(db, "Closed", isDeleted: true);
        var decorator = CreateAdminDecorator(db);

        Assert.Equal(ErrorCode.NotFound, (await decorator.ReorderPhotosAsync(Guid.NewGuid(), new ReorderDistilleryPhotosRequest(), CancellationToken.None)).ErrorCode);
        Assert.Equal(ErrorCode.NotFound, (await decorator.ReorderPhotosAsync(closed.Id, new ReorderDistilleryPhotosRequest(), CancellationToken.None)).ErrorCode);
    }

    [Fact]
    public async Task ReorderPhotosAsync_WhenTheIdsAreNotExactlyTheLivePhotos_ReturnsFail()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var first = SeedPhoto(db, ardbeg.Id, 0, isPrimary: true);
        var second = SeedPhoto(db, ardbeg.Id, 1);
        var deleted = SeedPhoto(db, ardbeg.Id, 2, isDeleted: true);
        var decorator = CreateAdminDecorator(db);

        List<Guid>?[] wrong =
        [
            null,
            [first.Id],
            [first.Id, second.Id, deleted.Id],
            [first.Id, first.Id],
            [first.Id, Guid.NewGuid()],
        ];

        foreach (var ids in wrong)
        {
            var result = await decorator.ReorderPhotosAsync(ardbeg.Id, new ReorderDistilleryPhotosRequest { PhotoIds = ids! }, CancellationToken.None);
            Assert.Equal("Send every photo of the distillery exactly once.", result.Error);
        }
    }

    [Fact]
    public async Task ReorderPhotosAsync_PutsThePhotosInTheGivenOrder_AndMakesTheFirstThePrimary()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");
        var first = SeedPhoto(db, ardbeg.Id, 0, isPrimary: true);
        var second = SeedPhoto(db, ardbeg.Id, 1);
        var third = SeedPhoto(db, ardbeg.Id, 2);

        var result = await CreateAdminDecorator(db).ReorderPhotosAsync(
            ardbeg.Id, new ReorderDistilleryPhotosRequest { PhotoIds = [third.Id, first.Id, second.Id] }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(new[] { third.Id, first.Id, second.Id }, result.Data!.Select(p => p.Id));
        var photos = db.DistilleryPhotos.AsNoTracking().ToDictionary(p => p.Id);
        Assert.Equal((0, true), (photos[third.Id].SortOrder, photos[third.Id].IsPrimary));
        Assert.Equal((1, false), (photos[first.Id].SortOrder, photos[first.Id].IsPrimary));
        Assert.Equal((2, false), (photos[second.Id].SortOrder, photos[second.Id].IsPrimary));
    }

    [Fact]
    public async Task ReorderPhotosAsync_WithNoPhotos_AcceptsAnEmptyOrder()
    {
        var db = CreateDb();
        var ardbeg = await SeedDistillery(db, "Ardbeg");

        var result = await CreateAdminDecorator(db).ReorderPhotosAsync(ardbeg.Id, new ReorderDistilleryPhotosRequest(), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Empty(result.Data!);
    }

    #endregion
}
