using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Products;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Decorators;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Tests.Services;

/// <summary>
/// An admin's corrections to the catalog (#126): editing a product, its image, and merging a duplicate into the product
/// that stays. Through the decorator unless a test is about the service alone.
/// </summary>
public sealed class ProductAdminServiceTests
{
    private static readonly Guid AdminId = Guid.NewGuid();

    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    // InMemory does not enforce the filtered unique index on CanonicalKey.
    private static AppDbContext CreateSqliteDb()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        return db;
    }

    /// <summary>A web root of its own under the temp folder, so image files never meet another test's.</summary>
    private static string NewWebRoot() => Path.Combine(Path.GetTempPath(), "VirtualBarTests", Guid.NewGuid().ToString("N"));

    private static IWebHostEnvironment Env(string webRoot)
    {
        var env = new Mock<IWebHostEnvironment>();
        env.Setup(e => e.WebRootPath).Returns(webRoot);
        env.Setup(e => e.ContentRootPath).Returns(Path.GetTempPath());
        return env.Object;
    }

    private static ICurrentUser CurrentUser(bool isAdmin)
    {
        var currentUser = new Mock<ICurrentUser>();
        currentUser.Setup(u => u.IsAdmin).Returns(isAdmin);
        currentUser.Setup(u => u.IsAuthenticated).Returns(true);
        currentUser.Setup(u => u.UserId).Returns(AdminId);
        return currentUser.Object;
    }

    private static ProductAdminService CreateService(AppDbContext db, string? webRoot = null) =>
        new(db, CurrentUser(isAdmin: true), Env(webRoot ?? NewWebRoot()));

    private static ProductAdminValidationDecorator CreateDecorator(AppDbContext db, bool isAdmin = true, string? webRoot = null) =>
        new(CreateService(db, webRoot), db, CurrentUser(isAdmin));

    private static Distillery SeedDistillery(AppDbContext db, string name = "Ardbeg", bool isDeleted = false)
    {
        var distillery = new Distillery { Name = name, Country = "Scotland", IsDeleted = isDeleted };
        db.Distilleries.Add(distillery);
        db.SaveChanges();
        return distillery;
    }

    private static Product SeedProduct(
        AppDbContext db,
        string name = "Uigeadail",
        string? brand = "Ardbeg",
        Distillery? distillery = null,
        int? age = null,
        int? volumeMl = 700,
        string? barcode = null,
        string? imageUrl = null,
        bool isDeleted = false)
    {
        var product = new Product
        {
            Name = name,
            Brand = brand,
            DistilleryId = distillery?.Id,
            Category = SpiritCategory.Whisky,
            Age = age,
            VolumeMl = volumeMl,
            Barcode = barcode,
            ImageUrl = imageUrl,
            CanonicalKey = ProductKey.For(distillery?.Name ?? brand, name, SpiritCategory.Whisky, age, null, volumeMl),
            Origin = ProductOrigin.Seeded,
            IsDeleted = isDeleted
        };
        db.Products.Add(product);
        db.SaveChanges();
        return product;
    }

    private static AppUser SeedUser(AppDbContext db)
    {
        var user = new AppUser
        {
            UserName = $"{Guid.NewGuid():N}@example.com",
            Email = $"{Guid.NewGuid():N}@example.com",
            DisplayName = "Collector"
        };
        db.Users.Add(user);
        db.SaveChanges();
        return user;
    }

    private static Bottle SeedBottle(AppDbContext db, Guid productId, bool isDeleted = false)
    {
        var bottle = new Bottle
        {
            UserId = Guid.NewGuid(),
            Name = "Uigedail",
            Category = SpiritCategory.Whisky,
            ProductId = productId,
            VintageYear = 2010,
            IsDeleted = isDeleted
        };
        db.Bottles.Add(bottle);
        db.SaveChanges();
        return bottle;
    }

    private static ProductBarcode SeedPair(AppDbContext db, Guid productId, string barcode, bool isDeleted = false)
    {
        var pair = new ProductBarcode
        {
            ProductId = productId,
            Barcode = barcode,
            AddedByUserId = Guid.NewGuid(),
            IsDeleted = isDeleted
        };
        db.ProductBarcodes.Add(pair);
        db.SaveChanges();
        return pair;
    }

    private static WishListItem SeedWish(AppDbContext db, Guid userId, Guid productId, bool isDeleted = false, DateTime? createdAt = null)
    {
        var wish = new WishListItem
        {
            UserId = userId,
            ProductId = productId,
            IsDeleted = isDeleted,
            CreatedAt = createdAt ?? DateTime.UtcNow
        };
        db.WishListItems.Add(wish);
        db.SaveChanges();
        return wish;
    }

    private static ProductRequest SeedApprovedRequest(AppDbContext db, Guid productId)
    {
        var request = new ProductRequest
        {
            UserId = Guid.NewGuid(),
            Name = "Uigedail",
            Category = SpiritCategory.Whisky,
            CanonicalKey = "whisky|ardbeg|uigedail",
            Status = ProductRequestStatus.Approved,
            ResolvedProductId = productId
        };
        db.ProductRequests.Add(request);
        db.SaveChanges();
        return request;
    }

    /// <summary>A full edit of a product: every field, as the edit form sends it.</summary>
    private static UpdateProductRequest Edit(
        string? name = "Uigeadail",
        string? brand = "Ardbeg",
        Guid? distilleryId = null,
        SpiritCategory category = SpiritCategory.Whisky,
        string? country = "Scotland",
        string? region = "Islay",
        int? age = null,
        int? vintageYear = null,
        int? releaseYear = null,
        double? abvPercent = 54.2,
        int? volumeMl = 700,
        string? barcode = null,
        string? description = null) => new()
    {
        Name = name,
        Brand = brand,
        DistilleryId = distilleryId,
        Category = category,
        Country = country,
        Region = region,
        Age = age,
        VintageYear = vintageYear,
        ReleaseYear = releaseYear,
        AbvPercent = abvPercent,
        VolumeMl = volumeMl,
        Barcode = barcode,
        Description = description
    };

    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static IFormFile CreateFormFile(string contentType = "image/png", long? length = null)
    {
        var file = new Mock<IFormFile>();
        file.Setup(f => f.FileName).Returns("image.html");
        file.Setup(f => f.ContentType).Returns(contentType);
        file.Setup(f => f.Length).Returns(length ?? PngBytes.Length);
        file.Setup(f => f.CopyToAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Returns<Stream, CancellationToken>((stream, cancellationToken) => stream.WriteAsync(PngBytes, cancellationToken).AsTask());
        return file.Object;
    }

    private static string FilePathOf(string webRoot, string url) =>
        Path.Combine(webRoot, url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));

    #region Admin only and a live product

    public static TheoryData<string> Actions => ["GetForEdit", "Update", "SetImage", "RemoveImage", "Merge"];

    private static Task<ErrorCode?> CallAsync(ProductAdminValidationDecorator decorator, string action, Guid productId, Guid targetId) =>
        action switch
        {
            "GetForEdit" => ErrorOf(decorator.GetForEditAsync(productId, CancellationToken.None)),
            "Update" => ErrorOf(decorator.UpdateAsync(productId, Edit(), CancellationToken.None)),
            "SetImage" => ErrorOf(decorator.SetImageAsync(productId, CreateFormFile(), CancellationToken.None)),
            "RemoveImage" => ErrorOf(decorator.RemoveImageAsync(productId, CancellationToken.None)),
            _ => ErrorOf(decorator.MergeAsync(productId, new MergeProductRequest { TargetProductId = targetId }, CancellationToken.None))
        };

    private static async Task<ErrorCode?> ErrorOf<T>(Task<Result<T>> call)
    {
        var result = await call;
        return result.Success ? null : result.ErrorCode;
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task Action_WhenTheCallerIsNotAnAdmin_ReturnsForbiddenAndChangesNothing(string action)
    {
        var db = CreateDb();
        var product = SeedProduct(db, name: "Uigedail");
        var target = SeedProduct(db);

        var error = await CallAsync(CreateDecorator(db, isAdmin: false), action, product.Id, target.Id);

        Assert.Equal(ErrorCode.Forbidden, error);
        var stored = await db.Products.AsNoTracking().SingleAsync(p => p.Id == product.Id);
        Assert.False(stored.IsDeleted);
        Assert.Null(stored.EditedAt);
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task Action_WhenTheProductIsUnknown_ReturnsNotFound(string action)
    {
        var db = CreateDb();
        var target = SeedProduct(db);

        var error = await CallAsync(CreateDecorator(db), action, Guid.NewGuid(), target.Id);

        Assert.Equal(ErrorCode.NotFound, error);
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task Action_WhenTheProductIsDeleted_ReturnsNotFound(string action)
    {
        var db = CreateDb();
        var product = SeedProduct(db, name: "Uigedail", isDeleted: true);
        var target = SeedProduct(db);

        var error = await CallAsync(CreateDecorator(db), action, product.Id, target.Id);

        Assert.Equal(ErrorCode.NotFound, error);
    }

    #endregion

    #region GetForEditAsync

    [Fact]
    public async Task GetForEditAsync_WhenTheProductHasOnlyADistillery_ReturnsTheStoredBrandWithoutTheFallback()
    {
        var db = CreateDb();
        var ardbeg = SeedDistillery(db);
        var product = SeedProduct(db, brand: null, distillery: ardbeg, barcode: "5010494195286", imageUrl: "/uploads/products/a.png");

        var result = await CreateDecorator(db).GetForEditAsync(product.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.Brand);
        Assert.Equal(ardbeg.Id, result.Data.DistilleryId);
        Assert.Equal("Ardbeg", result.Data.DistilleryName);
        Assert.Equal("5010494195286", result.Data.Barcode);
        Assert.Equal("/uploads/products/a.png", result.Data.ImageUrl);
        Assert.Equal(ProductOrigin.Seeded, result.Data.Origin);
        Assert.Null(result.Data.EditedAt);
    }

    [Fact]
    public async Task GetForEditAsync_WhenTheDistilleryIsDeleted_GivesNoDistilleryName()
    {
        var db = CreateDb();
        var product = SeedProduct(db, distillery: SeedDistillery(db, isDeleted: true));

        var result = await CreateDecorator(db).GetForEditAsync(product.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Data!.DistilleryId);
        Assert.Null(result.Data.DistilleryName);
    }

    #endregion

    #region UpdateAsync: validation

    public static TheoryData<UpdateProductRequest, string> InvalidEdits => new()
    {
        { Edit(name: null), "Name is required." },
        { Edit(name: "   "), "Name is required." },
        { Edit(name: new string('n', 201)), "Name must be 200 characters or fewer." },
        { Edit(brand: new string('b', 201)), "Brand must be 200 characters or fewer." },
        { Edit(category: (SpiritCategory)99), "Category is invalid." },
        { Edit(country: new string('c', 101)), "Country and region must be 100 characters or fewer." },
        { Edit(region: new string('r', 101)), "Country and region must be 100 characters or fewer." },
        { Edit(age: 0), "Age must be between 1 and 100 years." },
        { Edit(age: 101), "Age must be between 1 and 100 years." },
        { Edit(abvPercent: 0.5), "ABV must be between 1 and 96 percent." },
        { Edit(abvPercent: 96.5), "ABV must be between 1 and 96 percent." },
        { Edit(volumeMl: 19), "Volume must be between 20 and 6000 millilitres." },
        { Edit(volumeMl: 6001), "Volume must be between 20 and 6000 millilitres." },
        { Edit(barcode: "12345"), "Invalid barcode." },
        { Edit(barcode: "50104941952AB"), "Invalid barcode." },
        { Edit(description: new string('d', 4001)), "Description must be 4000 characters or fewer." },
        { Edit(vintageYear: 2010), "The name must contain the year." },
        { Edit(name: "Uigeadail 2010", vintageYear: 2010, releaseYear: 2010), "A product has a vintage year or a release year, not both." }
    };

    [Theory]
    [MemberData(nameof(InvalidEdits))]
    public async Task UpdateAsync_WhenAFieldIsInvalid_ReturnsTheProblemAndChangesNothing(UpdateProductRequest edit, string error)
    {
        var db = CreateDb();
        var product = SeedProduct(db, name: "Uigedail");

        var result = await CreateDecorator(db).UpdateAsync(product.Id, edit, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal(error, result.Error);
        var stored = await db.Products.AsNoTracking().SingleAsync();
        Assert.Equal("Uigedail", stored.Name);
        Assert.Null(stored.EditedAt);
    }

    [Fact]
    public async Task UpdateAsync_WhenTheDistilleryIsUnknown_ReturnsValidationError()
    {
        var db = CreateDb();
        var product = SeedProduct(db);

        var result = await CreateDecorator(db).UpdateAsync(product.Id, Edit(distilleryId: Guid.NewGuid()), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("Distillery not found.", result.Error);
    }

    [Fact]
    public async Task UpdateAsync_WhenTheDistilleryIsDeleted_ReturnsValidationError()
    {
        var db = CreateDb();
        var product = SeedProduct(db);
        var deleted = SeedDistillery(db, isDeleted: true);

        var result = await CreateDecorator(db).UpdateAsync(product.Id, Edit(distilleryId: deleted.Id), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("Distillery not found.", result.Error);
    }

    /// <summary>The fixed fields are those of another live product: the two are the same bottle, to be merged instead.</summary>
    [Fact]
    public async Task UpdateAsync_WhenAnotherLiveProductHasTheNewKey_ReturnsConflictWithTheDuplicateReason()
    {
        var db = CreateDb();
        SeedProduct(db);
        var typo = SeedProduct(db, name: "Uigedail");

        var result = await CreateDecorator(db).UpdateAsync(typo.Id, Edit(), CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(ProductErrorReasons.DuplicateProduct, result.Reason);
        Assert.Equal("Uigedail", (await db.Products.AsNoTracking().SingleAsync(p => p.Id == typo.Id)).Name);
    }

    [Fact]
    public async Task UpdateAsync_WhenOnlyADeletedProductHasTheNewKey_SavesTheEdit()
    {
        var db = CreateDb();
        SeedProduct(db, isDeleted: true);
        var typo = SeedProduct(db, name: "Uigedail");

        var result = await CreateDecorator(db).UpdateAsync(typo.Id, Edit(), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("Uigeadail", result.Data!.Name);
    }

    #endregion

    #region UpdateAsync: the edit

    [Fact]
    public async Task UpdateAsync_WhenValid_SavesEveryFieldTrimmedAndMarksTheProductEdited()
    {
        var db = CreateDb();
        var ardbeg = SeedDistillery(db);
        var product = SeedProduct(db, name: "Uigedail", distillery: ardbeg, barcode: "5010494195286");
        var edit = Edit(
            name: "  Uigeadail 2010  ",
            brand: "  ",
            distilleryId: ardbeg.Id,
            country: " Scotland ",
            region: "",
            age: 12,
            vintageYear: 2010,
            abvPercent: 54.2,
            volumeMl: 1000,
            barcode: " 5010494195279 ",
            description: "  Peated.  ");

        var result = await CreateDecorator(db).UpdateAsync(product.Id, edit, CancellationToken.None);

        Assert.True(result.Success);
        var stored = await db.Products.AsNoTracking().SingleAsync();
        Assert.Equal("Uigeadail 2010", stored.Name);
        Assert.Null(stored.Brand);
        Assert.Equal(ardbeg.Id, stored.DistilleryId);
        Assert.Equal("Scotland", stored.Country);
        Assert.Null(stored.Region);
        Assert.Equal(12, stored.Age);
        Assert.Equal(2010, stored.VintageYear);
        Assert.Null(stored.ReleaseYear);
        Assert.Equal(54.2, stored.AbvPercent);
        Assert.Equal(1000, stored.VolumeMl);
        Assert.Equal("5010494195279", stored.Barcode);
        Assert.Equal("Peated.", stored.Description);
        Assert.Equal(ProductKey.For("Ardbeg", "Uigeadail 2010", SpiritCategory.Whisky, 12, null, 1000), stored.CanonicalKey);
        Assert.NotNull(stored.EditedAt);
        Assert.Equal("Ardbeg", result.Data!.DistilleryName);
        Assert.Equal(stored.EditedAt, result.Data.EditedAt);
    }

    [Fact]
    public async Task UpdateAsync_WhenTheProductHasNoDistillery_KeysItByTheBrand()
    {
        var db = CreateDb();
        var product = SeedProduct(db, name: "Black Label", brand: "Johnnie Walker", age: 12);

        var result = await CreateDecorator(db).UpdateAsync(
            product.Id, Edit(name: "Black Label", brand: "Johnnie Walker", country: null, age: 12, volumeMl: 1000), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.DistilleryName);
        Assert.Null(result.Data.Country);
        var stored = await db.Products.AsNoTracking().SingleAsync();
        Assert.Equal(ProductKey.For("Johnnie Walker", "Black Label", SpiritCategory.Whisky, 12, null, 1000), stored.CanonicalKey);
    }

    /// <summary>The old key is retired, so the seeder never inserts the original seed row again as a duplicate.</summary>
    [Fact]
    public async Task UpdateAsync_WhenTheKeyChanges_RetiresTheOldKey()
    {
        var db = CreateDb();
        var product = SeedProduct(db, name: "Uigedail");
        var oldKey = product.CanonicalKey;

        await CreateDecorator(db).UpdateAsync(product.Id, Edit(), CancellationToken.None);

        var retired = await db.ProductRetiredKeys.AsNoTracking().SingleAsync();
        Assert.Equal(product.Id, retired.ProductId);
        Assert.Equal(oldKey, retired.CanonicalKey);
    }

    [Fact]
    public async Task UpdateAsync_WhenTheKeyStaysTheSame_RetiresNothing()
    {
        var db = CreateDb();
        var product = SeedProduct(db);

        var result = await CreateDecorator(db).UpdateAsync(product.Id, Edit(description: "Peated."), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Empty(await db.ProductRetiredKeys.ToListAsync());
    }

    /// <summary>Edited away from a key, back, and away again: the key is retired once.</summary>
    [Fact]
    public async Task UpdateAsync_WhenAKeyIsRetiredAgain_KeepsASingleRecordOfIt()
    {
        var db = CreateDb();
        var product = SeedProduct(db, name: "Uigedail");
        var decorator = CreateDecorator(db);

        await decorator.UpdateAsync(product.Id, Edit(), CancellationToken.None);
        await decorator.UpdateAsync(product.Id, Edit(name: "Uigedail"), CancellationToken.None);
        await decorator.UpdateAsync(product.Id, Edit(), CancellationToken.None);

        var retired = await db.ProductRetiredKeys.AsNoTracking().Select(k => k.CanonicalKey).OrderBy(k => k).ToListAsync();
        Assert.Equal(2, retired.Count);
        Assert.Equal(retired.Distinct().Count(), retired.Count);
    }

    /// <summary>
    /// Another live product took the key between the decorator's check and the save: the unique index refuses it,
    /// and the service answers the same Conflict, keeping none of the edit.
    /// </summary>
    [Fact]
    public async Task UpdateAsync_WhenTheUniqueIndexRefusesTheKey_ReturnsConflictWithTheDuplicateReason()
    {
        var db = CreateSqliteDb();
        SeedProduct(db);
        var typo = SeedProduct(db, name: "Uigedail");

        var result = await CreateService(db).UpdateAsync(typo.Id, Edit(), CancellationToken.None);

        Assert.Equal(ErrorCode.Conflict, result.ErrorCode);
        Assert.Equal(ProductErrorReasons.DuplicateProduct, result.Reason);
        Assert.Equal("Uigedail", (await db.Products.AsNoTracking().SingleAsync(p => p.Id == typo.Id)).Name);
        Assert.Empty(await db.ProductRetiredKeys.ToListAsync());
    }

    #endregion

    #region SetImageAsync and RemoveImageAsync

    public static TheoryData<string, long, string> InvalidFiles => new()
    {
        { "image/png", 0, "No file provided." },
        { "image/png", 10 * 1024 * 1024 + 1, "File must be under 10 MB." },
        { "image/svg+xml", 100, "Only JPEG, PNG and WebP images are allowed." }
    };

    [Theory]
    [MemberData(nameof(InvalidFiles))]
    public async Task SetImageAsync_WhenTheFileIsNotAcceptable_ReturnsValidationErrorAndSavesNothing(string contentType, long length, string error)
    {
        var db = CreateDb();
        var product = SeedProduct(db);
        var webRoot = NewWebRoot();

        var result = await CreateDecorator(db, webRoot: webRoot).SetImageAsync(product.Id, CreateFormFile(contentType, length), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal(error, result.Error);
        Assert.False(Directory.Exists(webRoot));
    }

    [Fact]
    public async Task SetImageAsync_WhenNoFileIsSent_ReturnsValidationError()
    {
        var db = CreateDb();
        var product = SeedProduct(db);

        var result = await CreateDecorator(db).SetImageAsync(product.Id, null!, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("No file provided.", result.Error);
    }

    /// <summary>The file is saved under the product uploads with the checked type's extension, never the file name's.</summary>
    [Fact]
    public async Task SetImageAsync_WhenValid_SavesTheFileAndKeepsThePreviousOne()
    {
        var db = CreateDb();
        var webRoot = NewWebRoot();
        var product = SeedProduct(db, imageUrl: "/uploads/products/old.png");
        var oldFile = FilePathOf(webRoot, "/uploads/products/old.png");
        Directory.CreateDirectory(Path.GetDirectoryName(oldFile)!);
        await File.WriteAllBytesAsync(oldFile, [1, 2, 3]);

        var result = await CreateDecorator(db, webRoot: webRoot).SetImageAsync(product.Id, CreateFormFile(), CancellationToken.None);

        Assert.True(result.Success);
        var url = result.Data!.ImageUrl!;
        Assert.StartsWith("/uploads/products/", url);
        Assert.EndsWith(".png", url);
        Assert.Equal(PngBytes, await File.ReadAllBytesAsync(FilePathOf(webRoot, url)));
        Assert.Equal(url, (await db.Products.AsNoTracking().SingleAsync()).ImageUrl);
        Assert.True(File.Exists(oldFile));
    }

    [Fact]
    public async Task RemoveImageAsync_WhenTheProductHasAnImage_TakesItOffAndKeepsTheFile()
    {
        var db = CreateDb();
        var webRoot = NewWebRoot();
        var product = SeedProduct(db, imageUrl: "/uploads/products/linked.png");
        var file = FilePathOf(webRoot, "/uploads/products/linked.png");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, [1, 2, 3]);

        var result = await CreateDecorator(db, webRoot: webRoot).RemoveImageAsync(product.Id, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Null(result.Data!.ImageUrl);
        Assert.Null((await db.Products.AsNoTracking().SingleAsync()).ImageUrl);
        Assert.True(File.Exists(file));
    }

    #endregion

    #region MergeAsync: guards

    [Fact]
    public async Task MergeAsync_WhenTheTargetIsTheSameProduct_ReturnsValidationError()
    {
        var db = CreateDb();
        var product = SeedProduct(db);

        var result = await CreateDecorator(db).MergeAsync(
            product.Id, new MergeProductRequest { TargetProductId = product.Id, DryRun = false }, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("A product cannot be merged into itself.", result.Error);
        Assert.False((await db.Products.AsNoTracking().SingleAsync()).IsDeleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MergeAsync_WhenTheTargetIsUnknownOrDeleted_ReturnsValidationError(bool targetExistsDeleted)
    {
        var db = CreateDb();
        var duplicate = SeedProduct(db, name: "Uigedail");
        var targetId = targetExistsDeleted ? SeedProduct(db, isDeleted: true).Id : Guid.NewGuid();

        var result = await CreateDecorator(db).MergeAsync(
            duplicate.Id, new MergeProductRequest { TargetProductId = targetId, DryRun = false }, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.ErrorCode);
        Assert.Equal("The product to keep was not found.", result.Error);
        Assert.False((await db.Products.AsNoTracking().SingleAsync(p => p.Id == duplicate.Id)).IsDeleted);
    }

    #endregion

    #region MergeAsync: what moves

    /// <summary>The duplicate's live bottles, wishes and approved requests, set up once for the merge tests.</summary>
    private sealed record MergeSetup(
        Product Duplicate,
        Product Target,
        Bottle LiveBottle,
        Bottle DeletedBottle,
        WishListItem MovedWish,
        WishListItem DoubleWish,
        WishListItem DeletedWish,
        ProductRequest Request);

    private static MergeSetup SeedMerge(AppDbContext db)
    {
        var duplicate = SeedProduct(db, name: "Uigedail");
        var target = SeedProduct(db);
        var wisher = SeedUser(db);
        var doubleWisher = SeedUser(db);
        SeedWish(db, doubleWisher.Id, target.Id);

        return new MergeSetup(
            duplicate,
            target,
            SeedBottle(db, duplicate.Id),
            SeedBottle(db, duplicate.Id, isDeleted: true),
            SeedWish(db, wisher.Id, duplicate.Id),
            SeedWish(db, doubleWisher.Id, duplicate.Id),
            SeedWish(db, SeedUser(db).Id, duplicate.Id, isDeleted: true),
            SeedApprovedRequest(db, duplicate.Id));
    }

    [Fact]
    public async Task MergeAsync_WhenADryRun_ReportsWhatWouldMoveAndChangesNothing()
    {
        var db = CreateDb();
        var setup = SeedMerge(db);
        SeedPair(db, setup.Duplicate.Id, "5010494195286");

        var result = await CreateDecorator(db).MergeAsync(
            setup.Duplicate.Id, new MergeProductRequest { TargetProductId = setup.Target.Id }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(result.Data!.DryRun);
        Assert.Equal(setup.Duplicate.Id, result.Data.ProductId);
        Assert.Equal(setup.Target.Id, result.Data.TargetProductId);
        Assert.Equal((1, 1, 1, 1, 1), (result.Data.BottlesMoved, result.Data.BarcodesMoved, result.Data.WishesMoved, result.Data.WishesRemoved, result.Data.RequestsMoved));

        Assert.False((await db.Products.AsNoTracking().SingleAsync(p => p.Id == setup.Duplicate.Id)).IsDeleted);
        Assert.Equal(setup.Duplicate.Id, (await db.Bottles.AsNoTracking().SingleAsync(b => b.Id == setup.LiveBottle.Id)).ProductId);
        Assert.Equal(setup.Duplicate.Id, (await db.ProductBarcodes.AsNoTracking().SingleAsync()).ProductId);
        Assert.Equal(setup.Duplicate.Id, (await db.WishListItems.AsNoTracking().SingleAsync(w => w.Id == setup.MovedWish.Id)).ProductId);
        Assert.False((await db.WishListItems.AsNoTracking().SingleAsync(w => w.Id == setup.DoubleWish.Id)).IsDeleted);
        Assert.Equal(setup.Duplicate.Id, (await db.ProductRequests.AsNoTracking().SingleAsync()).ResolvedProductId);
    }

    [Fact]
    public async Task MergeAsync_WhenNotADryRun_MovesEverythingToTheTargetAndDeletesTheDuplicate()
    {
        var db = CreateDb();
        var setup = SeedMerge(db);

        var result = await CreateDecorator(db).MergeAsync(
            setup.Duplicate.Id, new MergeProductRequest { TargetProductId = setup.Target.Id, DryRun = false }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.False(result.Data!.DryRun);
        Assert.Equal((1, 0, 1, 1, 1), (result.Data.BottlesMoved, result.Data.BarcodesMoved, result.Data.WishesMoved, result.Data.WishesRemoved, result.Data.RequestsMoved));

        var duplicate = await db.Products.AsNoTracking().SingleAsync(p => p.Id == setup.Duplicate.Id);
        Assert.True(duplicate.IsDeleted);
        Assert.NotNull(duplicate.DeletedAt);
        Assert.Equal(setup.Duplicate.CanonicalKey, duplicate.CanonicalKey);

        // The live bottle moves and keeps its own fields; the deleted one is left where it was.
        var moved = await db.Bottles.AsNoTracking().SingleAsync(b => b.Id == setup.LiveBottle.Id);
        Assert.Equal(setup.Target.Id, moved.ProductId);
        Assert.Equal("Uigedail", moved.Name);
        Assert.Equal(2010, moved.VintageYear);
        Assert.Equal(setup.Duplicate.Id, (await db.Bottles.AsNoTracking().SingleAsync(b => b.Id == setup.DeletedBottle.Id)).ProductId);

        // A collector who already wished for the target keeps one wish; a deleted wish stays as it was.
        Assert.Equal(setup.Target.Id, (await db.WishListItems.AsNoTracking().SingleAsync(w => w.Id == setup.MovedWish.Id)).ProductId);
        var doubleWish = await db.WishListItems.AsNoTracking().SingleAsync(w => w.Id == setup.DoubleWish.Id);
        Assert.True(doubleWish.IsDeleted);
        Assert.Equal(setup.Duplicate.Id, doubleWish.ProductId);
        Assert.Equal(setup.Duplicate.Id, (await db.WishListItems.AsNoTracking().SingleAsync(w => w.Id == setup.DeletedWish.Id)).ProductId);

        Assert.Equal(setup.Target.Id, (await db.ProductRequests.AsNoTracking().SingleAsync()).ResolvedProductId);
    }

    /// <summary>Two wishes of one collector for the duplicate become one wish for the target.</summary>
    [Fact]
    public async Task MergeAsync_WhenACollectorWishedTwiceForTheDuplicate_KeepsTheOlderWish()
    {
        var db = CreateDb();
        var duplicate = SeedProduct(db, name: "Uigedail");
        var target = SeedProduct(db);
        var collector = SeedUser(db);
        var older = SeedWish(db, collector.Id, duplicate.Id, createdAt: DateTime.UtcNow.AddDays(-2));
        var newer = SeedWish(db, collector.Id, duplicate.Id, createdAt: DateTime.UtcNow.AddDays(-1));

        var result = await CreateDecorator(db).MergeAsync(
            duplicate.Id, new MergeProductRequest { TargetProductId = target.Id, DryRun = false }, CancellationToken.None);

        Assert.Equal((1, 1), (result.Data!.WishesMoved, result.Data.WishesRemoved));
        Assert.Equal(target.Id, (await db.WishListItems.AsNoTracking().SingleAsync(w => w.Id == older.Id)).ProductId);
        Assert.True((await db.WishListItems.AsNoTracking().SingleAsync(w => w.Id == newer.Id)).IsDeleted);
    }

    #endregion

    #region MergeAsync: barcodes

    [Fact]
    public async Task MergeAsync_WhenTheDuplicateHasBarcodesTheTargetDoesNotKnow_MovesThem()
    {
        var db = CreateDb();
        var duplicate = SeedProduct(db, name: "Uigedail");
        var target = SeedProduct(db);
        var pair = SeedPair(db, duplicate.Id, "5010494195286");
        var removed = SeedPair(db, duplicate.Id, "5010494195279", isDeleted: true);

        var result = await CreateDecorator(db).MergeAsync(
            duplicate.Id, new MergeProductRequest { TargetProductId = target.Id, DryRun = false }, CancellationToken.None);

        Assert.Equal(1, result.Data!.BarcodesMoved);
        var moved = await db.ProductBarcodes.AsNoTracking().SingleAsync(b => b.Id == pair.Id);
        Assert.Equal(target.Id, moved.ProductId);
        Assert.False(moved.IsDeleted);
        // A barcode an admin removed from the duplicate stays its decision about the duplicate.
        Assert.Equal(duplicate.Id, (await db.ProductBarcodes.AsNoTracking().SingleAsync(b => b.Id == removed.Id)).ProductId);
    }

    /// <summary>
    /// The target knows the barcode in some form already (a pair, its own barcode, or a pair an admin removed from it):
    /// the duplicate's pair is not moved but removed.
    /// </summary>
    [Theory]
    [InlineData("pair")]
    [InlineData("own")]
    [InlineData("removed")]
    public async Task MergeAsync_WhenTheTargetAlreadyKnowsTheBarcodeInAnyForm_RemovesTheDuplicatesPair(string knownAs)
    {
        var db = CreateDb();
        var duplicate = SeedProduct(db, name: "Uigedail");
        var target = SeedProduct(db, barcode: knownAs == "own" ? "0082184090466" : null);
        if (knownAs != "own")
            SeedPair(db, target.Id, "0082184090466", isDeleted: knownAs == "removed");
        var pair = SeedPair(db, duplicate.Id, "082184090466");

        var result = await CreateDecorator(db).MergeAsync(
            duplicate.Id, new MergeProductRequest { TargetProductId = target.Id, DryRun = false }, CancellationToken.None);

        Assert.Equal(0, result.Data!.BarcodesMoved);
        var stored = await db.ProductBarcodes.AsNoTracking().SingleAsync(b => b.Id == pair.Id);
        Assert.True(stored.IsDeleted);
        Assert.Equal(duplicate.Id, stored.ProductId);
    }

    [Fact]
    public async Task MergeAsync_WhenTheTargetHasNoOwnBarcode_GivesItTheDuplicatesOwn()
    {
        var db = CreateDb();
        var duplicate = SeedProduct(db, name: "Uigedail", barcode: "5010494195286");
        var target = SeedProduct(db);

        var result = await CreateDecorator(db).MergeAsync(
            duplicate.Id, new MergeProductRequest { TargetProductId = target.Id, DryRun = false }, CancellationToken.None);

        Assert.Equal(1, result.Data!.BarcodesMoved);
        Assert.Equal("5010494195286", (await db.Products.AsNoTracking().SingleAsync(p => p.Id == target.Id)).Barcode);
        Assert.Empty(await db.ProductBarcodes.ToListAsync());
    }

    [Fact]
    public async Task MergeAsync_WhenTheTargetHasAnotherOwnBarcode_RecordsTheDuplicatesOwnAsAPairByTheAdmin()
    {
        var db = CreateDb();
        var duplicate = SeedProduct(db, name: "Uigedail", barcode: "5010494195286");
        var target = SeedProduct(db, barcode: "5010494195279");

        var result = await CreateDecorator(db).MergeAsync(
            duplicate.Id, new MergeProductRequest { TargetProductId = target.Id, DryRun = false }, CancellationToken.None);

        Assert.Equal(1, result.Data!.BarcodesMoved);
        Assert.Equal("5010494195279", (await db.Products.AsNoTracking().SingleAsync(p => p.Id == target.Id)).Barcode);
        var pair = await db.ProductBarcodes.AsNoTracking().SingleAsync();
        Assert.Equal((target.Id, "5010494195286", AdminId), (pair.ProductId, pair.Barcode, pair.AddedByUserId));
    }

    [Fact]
    public async Task MergeAsync_WhenTheDuplicatesOwnBarcodeIsAlreadyTheTargets_AddsNothing()
    {
        var db = CreateDb();
        var duplicate = SeedProduct(db, name: "Uigedail", barcode: "5010494195286");
        var target = SeedProduct(db, barcode: "5010494195286");

        var result = await CreateDecorator(db).MergeAsync(
            duplicate.Id, new MergeProductRequest { TargetProductId = target.Id, DryRun = false }, CancellationToken.None);

        Assert.Equal(0, result.Data!.BarcodesMoved);
        Assert.Empty(await db.ProductBarcodes.ToListAsync());
    }

    #endregion
}
