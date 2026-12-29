using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.WishList;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Decorators;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Tests.Services;

public sealed class WishListServiceTests
{
    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static ICurrentUser CreateCurrentUser(Guid userId)
    {
        var mock = new Mock<ICurrentUser>();
        mock.Setup(u => u.UserId).Returns(userId);
        mock.Setup(u => u.IsAuthenticated).Returns(true);
        return mock.Object;
    }

    private static IWishListService CreateService(AppDbContext db, Guid currentUserId)
    {
        var currentUser = CreateCurrentUser(currentUserId);
        var env = Mock.Of<IWebHostEnvironment>(e => e.WebRootPath == Path.GetTempPath());
        var inner = new WishListService(db, currentUser, env);
        return new WishListValidationDecorator(inner, db, currentUser);
    }

    private static (IWishListService service, string tempRoot) CreateServiceWithTempRoot(AppDbContext db, Guid userId)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempRoot);
        var env = Mock.Of<IWebHostEnvironment>(e => e.WebRootPath == tempRoot);
        var currentUser = CreateCurrentUser(userId);
        var inner = new WishListService(db, currentUser, env);
        var service = new WishListValidationDecorator(inner, db, currentUser);
        return (service, tempRoot);
    }

    private static IFormFile CreateFakeFile(string contentType, long sizeBytes, string fileName = "test.jpg")
    {
        var stream = new MemoryStream(new byte[sizeBytes]);
        var mock = new Mock<IFormFile>();
        mock.Setup(f => f.ContentType).Returns(contentType);
        mock.Setup(f => f.Length).Returns(sizeBytes);
        mock.Setup(f => f.FileName).Returns(fileName);
        mock.Setup(f => f.CopyToAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Returns((Stream target, CancellationToken ct) => stream.CopyToAsync(target, ct));
        return mock.Object;
    }

    private static AppUser SeedUser(AppDbContext db, string name = "Test User")
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = $"{name}@example.com",
            Email = $"{name}@example.com",
            DisplayName = name
        };
        db.Users.Add(user);
        db.SaveChanges();
        return user;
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
        string name = "Lagavulin 16",
        bool isDeleted = false,
        string? brand = "Lagavulin",
        Distillery? distillery = null)
    {
        var product = new Product
        {
            Name = name,
            Brand = brand,
            DistilleryId = distillery?.Id,
            Category = SpiritCategory.Whisky,
            CanonicalKey = $"lagavulin|{name.ToLowerInvariant()}|whisky",
            Origin = ProductOrigin.Seeded,
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? DateTime.UtcNow : null
        };
        db.Products.Add(product);
        db.SaveChanges();
        return product;
    }

    private static WishListItem SeedItem(
        AppDbContext db,
        Guid userId,
        string? bottleName = "Looking for Lagavulin",
        Guid? distilleryId = null,
        SpiritCategory? category = SpiritCategory.Whisky,
        string? imageUrl = null,
        bool isDeleted = false,
        Guid? productId = null)
    {
        var item = new WishListItem
        {
            UserId = userId,
            BottleName = bottleName,
            DistilleryId = distilleryId,
            Category = category,
            ProductId = productId,
            ImageUrl = imageUrl,
            IsDeleted = isDeleted,
            DeletedAt = isDeleted ? DateTime.UtcNow : null
        };
        db.WishListItems.Add(item);
        db.SaveChanges();
        return item;
    }

    #region GetWishListAsync

    [Fact]
    public async Task GetWishListAsync_WhenNoItems_ReturnsEmptyList()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateService(db, user.Id);

        var result = await service.GetWishListAsync(CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Data);
        Assert.Empty(result.Data);
    }

    [Fact]
    public async Task GetWishListAsync_WhenHasItems_ReturnsOnlyOwnItems()
    {
        var db = CreateDbContext();
        var user = SeedUser(db, "User");
        var other = SeedUser(db, "Other");
        var ardbeg = SeedDistillery(db, "Ardbeg");
        var macallan = SeedDistillery(db, "Macallan");
        SeedItem(db, user.Id, distilleryId: ardbeg.Id);
        SeedItem(db, other.Id, distilleryId: macallan.Id);
        var service = CreateService(db, user.Id);

        var result = await service.GetWishListAsync(CancellationToken.None);

        Assert.True(result.Success);
        Assert.Single(result.Data!);
        Assert.Equal("Ardbeg", result.Data![0].DistilleryName);
    }

    [Fact]
    public async Task GetWishListAsync_WhenHasDeletedItem_ExcludesDeleted()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var visible = SeedDistillery(db, "Visible");
        var deleted = SeedDistillery(db, "Deleted");
        SeedItem(db, user.Id, distilleryId: visible.Id);
        SeedItem(db, user.Id, distilleryId: deleted.Id, isDeleted: true);
        var service = CreateService(db, user.Id);

        var result = await service.GetWishListAsync(CancellationToken.None);

        Assert.True(result.Success);
        Assert.Single(result.Data!);
        Assert.Equal("Visible", result.Data![0].DistilleryName);
    }

    [Fact]
    public async Task GetWishListAsync_WhenItemTargetsProduct_ReturnsProductIdAndName()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, "Lagavulin 16");
        SeedItem(db, user.Id, category: null, productId: product.Id);
        var service = CreateService(db, user.Id);

        var result = await service.GetWishListAsync(CancellationToken.None);

        Assert.True(result.Success);
        var item = Assert.Single(result.Data!);
        Assert.Equal(product.Id, item.ProductId);
        Assert.Equal("Lagavulin 16", item.ProductName);
    }

    [Fact]
    public async Task GetWishListAsync_WhenItemHasNoProduct_ReturnsNullProduct()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        SeedItem(db, user.Id, category: SpiritCategory.Rum);
        var service = CreateService(db, user.Id);

        var result = await service.GetWishListAsync(CancellationToken.None);

        Assert.True(result.Success);
        var item = Assert.Single(result.Data!);
        Assert.Null(item.ProductId);
        Assert.Null(item.ProductName);
        Assert.Null(item.ProductBrand);
    }

    [Fact]
    public async Task GetWishListAsync_WhenProductIsDeleted_KeepsIdButHidesName()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, "Withdrawn product", isDeleted: true);
        SeedItem(db, user.Id, category: null, productId: product.Id);
        var service = CreateService(db, user.Id);

        var result = await service.GetWishListAsync(CancellationToken.None);

        Assert.True(result.Success);
        var item = Assert.Single(result.Data!);
        Assert.Equal(product.Id, item.ProductId);
        Assert.Null(item.ProductName);
        Assert.Null(item.ProductBrand);
    }

    /// <summary>
    /// A catalog name leaves the brand out ("16 Year Old"), so a wish showed only that and nobody could tell whose
    /// product was wanted (#159). The wish carries the product's brand.
    /// </summary>
    [Fact]
    public async Task GetWishListAsync_WhenItemTargetsProduct_ReturnsProductBrand()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, "16 Year Old", brand: "Lagavulin");
        SeedItem(db, user.Id, category: null, productId: product.Id);
        var service = CreateService(db, user.Id);

        var result = await service.GetWishListAsync(CancellationToken.None);

        Assert.Equal("Lagavulin", Assert.Single(result.Data!).ProductBrand);
    }

    /// <summary>A product with no brand of its own is named by its live distillery, as in the catalog (#159).</summary>
    [Fact]
    public async Task GetWishListAsync_WhenProductHasNoBrand_ReturnsDistilleryAsBrand()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, "10 Year Old", brand: null, distillery: SeedDistillery(db, "Ardbeg"));
        SeedItem(db, user.Id, category: null, productId: product.Id);
        var service = CreateService(db, user.Id);

        var result = await service.GetWishListAsync(CancellationToken.None);

        Assert.Equal("Ardbeg", Assert.Single(result.Data!).ProductBrand);
    }

    /// <summary>A deleted distillery names nothing, so a product with no brand has none (#159).</summary>
    [Fact]
    public async Task GetWishListAsync_WhenProductHasNoBrandAndItsDistilleryIsDeleted_ReturnsNullBrand()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var distillery = SeedDistillery(db, "Closed", isDeleted: true);
        var product = SeedProduct(db, "10 Year Old", brand: null, distillery: distillery);
        SeedItem(db, user.Id, category: null, productId: product.Id);
        var service = CreateService(db, user.Id);

        var result = await service.GetWishListAsync(CancellationToken.None);

        Assert.Null(Assert.Single(result.Data!).ProductBrand);
    }

    [Fact]
    public async Task GetWishListAsync_WithCancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.GetWishListAsync(cts.Token));
    }

    #endregion

    #region GetAllAsync

    [Fact]
    public async Task GetAllAsync_WhenNoItems_ReturnsEmptyList()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateService(db, user.Id);

        var result = await service.GetAllAsync(CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Data);
        Assert.Empty(result.Data);
    }

    [Fact]
    public async Task GetAllAsync_WhenHasItems_ReturnsAllUsersItems()
    {
        var db = CreateDbContext();
        var userA = SeedUser(db, "Alice");
        var userB = SeedUser(db, "Bob");
        var ardbeg = SeedDistillery(db, "Ardbeg");
        var macallan = SeedDistillery(db, "Macallan");
        SeedItem(db, userA.Id, distilleryId: ardbeg.Id, imageUrl: "/uploads/wishlist/ardbeg.jpg");
        SeedItem(db, userB.Id, distilleryId: macallan.Id);
        var service = CreateService(db, userA.Id);

        var result = await service.GetAllAsync(CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(2, result.Data!.Count);

        var alice = Assert.Single(result.Data, i => i.DistilleryName == "Ardbeg");
        Assert.Equal(userA.Id, alice.UserId);
        Assert.Equal("Alice", alice.UserDisplayName);
        Assert.Equal("/uploads/wishlist/ardbeg.jpg", alice.ImageUrl);

        var bob = Assert.Single(result.Data, i => i.DistilleryName == "Macallan");
        Assert.Equal(userB.Id, bob.UserId);
        Assert.Equal("Bob", bob.UserDisplayName);
    }

    [Fact]
    public async Task GetAllAsync_WhenHasDeletedItem_ExcludesDeleted()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var visible = SeedDistillery(db, "Visible");
        var deleted = SeedDistillery(db, "Deleted");
        SeedItem(db, user.Id, distilleryId: visible.Id);
        SeedItem(db, user.Id, distilleryId: deleted.Id, isDeleted: true);
        var service = CreateService(db, user.Id);

        var result = await service.GetAllAsync(CancellationToken.None);

        Assert.True(result.Success);
        Assert.Single(result.Data!);
        Assert.Equal("Visible", result.Data![0].DistilleryName);
    }

    [Fact]
    public async Task GetAllAsync_WhenItemTargetsProduct_ReturnsProductIdAndName()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, "Lagavulin 16");
        SeedItem(db, user.Id, category: null, productId: product.Id);
        var service = CreateService(db, user.Id);

        var result = await service.GetAllAsync(CancellationToken.None);

        Assert.True(result.Success);
        var item = Assert.Single(result.Data!);
        Assert.Equal(product.Id, item.ProductId);
        Assert.Equal("Lagavulin 16", item.ProductName);
    }

    [Fact]
    public async Task GetAllAsync_WhenProductIsDeleted_KeepsIdButHidesName()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, "Withdrawn product", isDeleted: true);
        SeedItem(db, user.Id, category: null, productId: product.Id);
        var service = CreateService(db, user.Id);

        var result = await service.GetAllAsync(CancellationToken.None);

        Assert.True(result.Success);
        var item = Assert.Single(result.Data!);
        Assert.Equal(product.Id, item.ProductId);
        Assert.Null(item.ProductName);
        Assert.Null(item.ProductBrand);
    }

    /// <summary>
    /// The marketplace's "Looking for" card showed only "16 Year Old", with no brand, so a seller could not tell what
    /// was wanted (#159). Every wish carries the product's brand.
    /// </summary>
    [Fact]
    public async Task GetAllAsync_WhenItemTargetsProduct_ReturnsProductBrand()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, "16 Year Old", brand: "Lagavulin");
        SeedItem(db, user.Id, category: null, productId: product.Id);
        var service = CreateService(db, user.Id);

        var result = await service.GetAllAsync(CancellationToken.None);

        Assert.Equal("Lagavulin", Assert.Single(result.Data!).ProductBrand);
    }

    /// <summary>A product with no brand of its own is named by its live distillery, as in the catalog (#159).</summary>
    [Fact]
    public async Task GetAllAsync_WhenProductHasNoBrand_ReturnsDistilleryAsBrand()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, "10 Year Old", brand: null, distillery: SeedDistillery(db, "Ardbeg"));
        SeedItem(db, user.Id, category: null, productId: product.Id);
        var service = CreateService(db, user.Id);

        var result = await service.GetAllAsync(CancellationToken.None);

        Assert.Equal("Ardbeg", Assert.Single(result.Data!).ProductBrand);
    }

    /// <summary>A deleted distillery names nothing, so a product with no brand has none (#159).</summary>
    [Fact]
    public async Task GetAllAsync_WhenProductHasNoBrandAndItsDistilleryIsDeleted_ReturnsNullBrand()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var distillery = SeedDistillery(db, "Closed", isDeleted: true);
        var product = SeedProduct(db, "10 Year Old", brand: null, distillery: distillery);
        SeedItem(db, user.Id, category: null, productId: product.Id);
        var service = CreateService(db, user.Id);

        var result = await service.GetAllAsync(CancellationToken.None);

        Assert.Null(Assert.Single(result.Data!).ProductBrand);
    }

    [Fact]
    public async Task GetAllAsync_WithCancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.GetAllAsync(cts.Token));
    }

    [Fact]
    public async Task GetAllAsync_WhenHasItems_OrderedByCreatedAtDescending()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);

        var older = new WishListItem
        {
            UserId = user.Id,
            BottleName = "Older",
            Category = SpiritCategory.Whisky,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        var newer = new WishListItem
        {
            UserId = user.Id,
            BottleName = "Newer",
            Category = SpiritCategory.Whisky,
            CreatedAt = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        db.WishListItems.AddRange(older, newer);
        db.SaveChanges();

        var service = CreateService(db, user.Id);

        var result = await service.GetAllAsync(CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(2, result.Data!.Count);
        Assert.Equal("Newer", result.Data![0].BottleName);
        Assert.Equal("Older", result.Data![1].BottleName);
    }

    #endregion

    #region AddItemAsync

    [Fact]
    public async Task AddItemAsync_WhenNoCriteria_ReturnsFail()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateService(db, user.Id);
        var request = new AddWishListItemRequest { BottleName = "Something", DistilleryId = null, Category = null };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("At least one matching criterion (product, distillery or category) is required.", result.Error);
    }

    [Fact]
    public async Task AddWishListItem_WhenDistilleryIdNotFound_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateService(db, user.Id);
        var request = new AddWishListItemRequest { DistilleryId = Guid.NewGuid() };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Distillery not found.", result.Error);
    }

    [Fact]
    public async Task AddItemAsync_WhenOnlyDistillery_Succeeds()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var distillery = SeedDistillery(db, "Springbank");
        var service = CreateService(db, user.Id);
        var request = new AddWishListItemRequest { DistilleryId = distillery.Id, Category = null, ImageUrl = "/uploads/wishlist/abc.jpg" };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Data);
        Assert.Equal(distillery.Id, result.Data.DistilleryId);
        Assert.Equal("Springbank", result.Data.DistilleryName);
        Assert.Null(result.Data.Category);
        Assert.Equal("/uploads/wishlist/abc.jpg", result.Data.ImageUrl);
        Assert.NotEqual(Guid.Empty, result.Data.Id);
    }

    /// <summary>
    /// A wish stored any address as its image, and every collector who opened the marketplace's wishes loaded it, so its
    /// owner learned who looked and when (#297). Only an image uploaded for a wish is accepted.
    /// </summary>
    [Theory]
    [InlineData("https://example.com/any.png")]
    [InlineData("//example.com/any.png")]
    [InlineData("data:image/png;base64,iVBORw0KGgo=")]
    [InlineData("/uploads/bottles/someone-else.png")]
    [InlineData("/uploads/wishlist/")]
    [InlineData("/uploads/wishlist/../bottles/a.png")]
    [InlineData("")]
    public async Task AddItemAsync_WhenTheImageIsNotAWishUpload_ReturnsFailAndStoresNothing(string imageUrl)
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateService(db, user.Id);
        var request = new AddWishListItemRequest { Category = SpiritCategory.Rum, ImageUrl = imageUrl };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("The image must be an image uploaded for a wish.", result.Error);
        Assert.Empty(await db.WishListItems.ToListAsync());
    }

    [Fact]
    public async Task AddItemAsync_WhenTheImageIsAWishUpload_StoresIt()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var distillery = SeedDistillery(db, "Bowmore");
        var service = CreateService(db, user.Id);
        var request = new AddWishListItemRequest { DistilleryId = distillery.Id, ImageUrl = "/uploads/wishlist/img.jpg" };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Data);
        Assert.Equal("/uploads/wishlist/img.jpg", result.Data.ImageUrl);

        var stored = await db.WishListItems.SingleAsync();
        Assert.Equal("/uploads/wishlist/img.jpg", stored.ImageUrl);
    }

    [Fact]
    public async Task AddItemAsync_WhenOnlyCategory_Succeeds()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateService(db, user.Id);
        var request = new AddWishListItemRequest { DistilleryId = null, Category = SpiritCategory.Rum };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Data);
        Assert.Null(result.Data.DistilleryId);
        Assert.Null(result.Data.DistilleryName);
        Assert.Equal(SpiritCategory.Rum, result.Data.Category);
    }

    [Fact]
    public async Task AddItemAsync_WhenBothCriteria_Succeeds()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var distillery = SeedDistillery(db, "Glenfarclas");
        var service = CreateService(db, user.Id);
        var request = new AddWishListItemRequest
        {
            BottleName = "Dream bottle",
            DistilleryId = distillery.Id,
            Category = SpiritCategory.Whisky
        };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Data);
        Assert.Equal("Dream bottle", result.Data.BottleName);
        Assert.Equal(distillery.Id, result.Data.DistilleryId);
        Assert.Equal("Glenfarclas", result.Data.DistilleryName);
        Assert.Equal(SpiritCategory.Whisky, result.Data.Category);

        var stored = await db.WishListItems.SingleAsync();
        Assert.Equal(user.Id, stored.UserId);
    }

    [Fact]
    public async Task AddItemAsync_WhenProductIdNotFound_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateService(db, user.Id);
        var request = new AddWishListItemRequest { ProductId = Guid.NewGuid() };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Product not found.", result.Error);
        Assert.Empty(db.WishListItems);
    }

    [Fact]
    public async Task AddItemAsync_WhenProductIsDeleted_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, isDeleted: true);
        var service = CreateService(db, user.Id);
        var request = new AddWishListItemRequest { ProductId = product.Id };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Product not found.", result.Error);
        Assert.Empty(db.WishListItems);
    }

    [Fact]
    public async Task AddItemAsync_WhenOnlyProduct_Succeeds()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, "Lagavulin 16");
        var service = CreateService(db, user.Id);
        var request = new AddWishListItemRequest { ProductId = product.Id };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Data);
        Assert.Equal(product.Id, result.Data.ProductId);
        Assert.Equal("Lagavulin 16", result.Data.ProductName);
        Assert.Null(result.Data.DistilleryId);
        Assert.Null(result.Data.Category);

        var stored = await db.WishListItems.SingleAsync();
        Assert.Equal(product.Id, stored.ProductId);
        Assert.Equal(user.Id, stored.UserId);
    }

    [Fact]
    public async Task AddItemAsync_WhenNoProduct_ReturnsNullProduct()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var service = CreateService(db, user.Id);
        var request = new AddWishListItemRequest { Category = SpiritCategory.Gin };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.ProductId);
        Assert.Null(result.Data.ProductName);
        Assert.Null(result.Data.ProductBrand);
    }

    /// <summary>The added wish answers with the product's brand, so the list shows it at once (#159).</summary>
    [Fact]
    public async Task AddItemAsync_WhenOnlyProduct_ReturnsProductBrand()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, "16 Year Old", brand: "Lagavulin");
        var service = CreateService(db, user.Id);

        var request = new AddWishListItemRequest { ProductId = product.Id };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("Lagavulin", result.Data!.ProductBrand);
    }

    /// <summary>A product with no brand of its own is named by its live distillery, as in the catalog (#159).</summary>
    [Fact]
    public async Task AddItemAsync_WhenProductHasNoBrand_ReturnsDistilleryAsBrand()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var product = SeedProduct(db, "10 Year Old", brand: null, distillery: SeedDistillery(db, "Ardbeg"));
        var service = CreateService(db, user.Id);

        var request = new AddWishListItemRequest { ProductId = product.Id };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("Ardbeg", result.Data!.ProductBrand);
    }

    /// <summary>A deleted distillery names nothing, so a product with no brand has none (#159).</summary>
    [Fact]
    public async Task AddItemAsync_WhenProductHasNoBrandAndItsDistilleryIsDeleted_ReturnsNullBrand()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var distillery = SeedDistillery(db, "Closed", isDeleted: true);
        var product = SeedProduct(db, "10 Year Old", brand: null, distillery: distillery);
        var service = CreateService(db, user.Id);

        var request = new AddWishListItemRequest { ProductId = product.Id };

        var result = await service.AddItemAsync(request, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.ProductBrand);
    }

    /// <summary>The added wish answers with every field, and exactly as the list then shows it (#256).</summary>
    [Fact]
    public async Task AddItemAsync_WhenEveryFieldIsGiven_ReturnsTheWishAsTheListShowsIt()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var distillery = SeedDistillery(db, "Ardbeg");
        var product = SeedProduct(db, "10 Year Old", brand: "Ardbeg Distillery", distillery: distillery);
        var service = CreateService(db, user.Id);
        var request = new AddWishListItemRequest
        {
            BottleName = "Ardbeg 10",
            DistilleryId = distillery.Id,
            Category = SpiritCategory.Whisky,
            ProductId = product.Id,
            ImageUrl = "/uploads/wishlist/ardbeg.jpg",
        };

        var added = await service.AddItemAsync(request, CancellationToken.None);
        var list = await service.GetWishListAsync(CancellationToken.None);

        Assert.True(added.Success);
        var stored = await db.WishListItems.AsNoTracking().SingleAsync();
        Assert.Equivalent(
            new
            {
                stored.Id,
                BottleName = "Ardbeg 10",
                DistilleryId = (Guid?)distillery.Id,
                DistilleryName = "Ardbeg",
                Category = (SpiritCategory?)SpiritCategory.Whisky,
                ProductId = (Guid?)product.Id,
                ProductName = "10 Year Old",
                ProductBrand = "Ardbeg Distillery",
                ImageUrl = "/uploads/wishlist/ardbeg.jpg",
                stored.CreatedAt,
            },
            added.Data,
            strict: true);
        Assert.Equivalent(added.Data, Assert.Single(list.Data!), strict: true);
    }

    [Fact]
    public async Task AddItemAsync_WithCancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.AddItemAsync(new AddWishListItemRequest { DistilleryId = Guid.NewGuid() }, cts.Token));
    }

    #endregion

    #region RemoveItemAsync

    [Fact]
    public async Task RemoveItemAsync_WhenNotFound_ReturnsNotFound()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());

        var result = await service.RemoveItemAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Wish list item not found.", result.Error);
    }

    [Fact]
    public async Task RemoveItemAsync_WhenBelongsToAnotherUser_ReturnsForbidden()
    {
        var db = CreateDbContext();
        var owner = SeedUser(db, "Owner");
        var item = SeedItem(db, owner.Id);
        var service = CreateService(db, Guid.NewGuid());

        var result = await service.RemoveItemAsync(item.Id, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Forbidden.", result.Error);
    }

    [Fact]
    public async Task RemoveItemAsync_WhenValid_SoftDeletes()
    {
        var db = CreateDbContext();
        var user = SeedUser(db);
        var item = SeedItem(db, user.Id);
        var service = CreateService(db, user.Id);

        var result = await service.RemoveItemAsync(item.Id, CancellationToken.None);

        Assert.True(result.Success);
        var stored = await db.WishListItems.FindAsync(item.Id);
        Assert.True(stored!.IsDeleted);
        Assert.NotNull(stored.DeletedAt);
    }

    [Fact]
    public async Task RemoveItemAsync_WithCancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.RemoveItemAsync(Guid.NewGuid(), cts.Token));
    }

    #endregion

    #region UploadImageAsync

    [Fact]
    public async Task UploadImageAsync_WhenFileIsNull_ReturnsFail()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());

        var result = await service.UploadImageAsync(null!, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("File is required.", result.Error);
    }

    [Fact]
    public async Task UploadImageAsync_WhenFileIsEmpty_ReturnsFail()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());
        var file = CreateFakeFile("image/jpeg", 0);

        var result = await service.UploadImageAsync(file, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("File is required.", result.Error);
    }

    [Fact]
    public async Task UploadImageAsync_WhenInvalidContentType_ReturnsFail()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());
        var file = CreateFakeFile("application/pdf", 1024);

        var result = await service.UploadImageAsync(file, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Only JPEG, PNG and WebP images are allowed.", result.Error);
    }

    [Fact]
    public async Task UploadImageAsync_WhenFileTooLarge_ReturnsFail()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());
        var file = CreateFakeFile("image/jpeg", 6 * 1024 * 1024);

        var result = await service.UploadImageAsync(file, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("File size must not exceed 5 MB.", result.Error);
    }

    [Fact]
    public async Task UploadImageAsync_WhenValid_ReturnsUrlAndSavesFile()
    {
        var db = CreateDbContext();
        var (service, tempRoot) = CreateServiceWithTempRoot(db, Guid.NewGuid());

        try
        {
            var file = CreateFakeFile("image/jpeg", 1024, "photo.jpg");

            var result = await service.UploadImageAsync(file, CancellationToken.None);

            Assert.True(result.Success);
            Assert.NotNull(result.Data);
            Assert.StartsWith("/uploads/wishlist/", result.Data);

            var relativePath = result.Data!.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            var fullPath = Path.Combine(tempRoot, relativePath);
            Assert.True(File.Exists(fullPath));
        }
        finally
        {
            Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public async Task UploadImageAsync_WithCancelledToken_Throws()
    {
        var db = CreateDbContext();
        var service = CreateService(db, Guid.NewGuid());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => service.UploadImageAsync(CreateFakeFile("image/jpeg", 1024), cts.Token));
    }

    #endregion
}
