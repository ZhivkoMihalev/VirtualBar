using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VirtualBar.HttpTests.Support;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.HttpTests.Access;

/// <summary>
/// The admin-only actions (#68): writing news, resolving product requests, pruning price snapshots and correcting the
/// barcodes collectors gave products (#49), the distillery profiles (#142), and editing and merging catalog products
/// (#126). A collector is refused with 403; an
/// admin, made through the app's database and logged in again (<see cref="Collector.RegisterAdminAsync"/>), succeeds.
/// So the tests also prove that the <c>isAdmin</c> claim travels from login, through the JWT, to the decorators.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AdminTests(ApiHosts hosts)
{
    private ApiFactory Api => hosts.ConfirmationOff;

    [SqlServerFact]
    public async Task CreateNews_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.PostAsJsonAsync("/api/news", CollectorApi.NewsPost("Not allowed"));

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task CreateNews_WhenTheCallerIsAnAdmin_Returns201AndPublishesThePost()
    {
        var admin = await Collector.RegisterAdminAsync(Api, "admin");
        var title = CollectorApi.UniqueName("news");

        var response = await admin.Client.PostAsJsonAsync("/api/news", CollectorApi.NewsPost(title));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.JsonAsync()).GetProperty("id").GetGuid();
        var published = await Api.CreateClient().GetAsync($"/api/news/{id}?lang=bg");
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        Assert.Equal(title, (await published.JsonAsync()).GetProperty("title").GetString());
    }

    [SqlServerFact]
    public async Task UpdateNews_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var postId = await (await Collector.RegisterAdminAsync(Api, "admin")).CreateNewsPostAsync();
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.PutAsJsonAsync($"/api/news/{postId}", CollectorApi.NewsPost("Not allowed"));

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task UpdateNews_WhenTheCallerIsAnAdmin_Returns200WithTheNewTitle()
    {
        var admin = await Collector.RegisterAdminAsync(Api, "admin");
        var postId = await admin.CreateNewsPostAsync();
        var title = CollectorApi.UniqueName("updated news");

        var response = await admin.Client.PutAsJsonAsync($"/api/news/{postId}", CollectorApi.NewsPost(title));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(title, (await response.JsonAsync()).GetProperty("title").GetString());
    }

    [SqlServerFact]
    public async Task DeleteNews_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var postId = await (await Collector.RegisterAdminAsync(Api, "admin")).CreateNewsPostAsync();
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.DeleteAsync($"/api/news/{postId}");

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task DeleteNews_WhenTheCallerIsAnAdmin_Returns204AndThePostIsGone()
    {
        var admin = await Collector.RegisterAdminAsync(Api, "admin");
        var postId = await admin.CreateNewsPostAsync();

        var response = await admin.Client.DeleteAsync($"/api/news/{postId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Api.CreateClient().GetAsync($"/api/news/{postId}")).StatusCode);
    }

    [SqlServerFact]
    public async Task UploadNewsCover_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.PostAsync("/api/news/upload-cover", CollectorApi.ImageForm(CollectorApi.Png));

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task UploadNewsCover_WhenTheCallerIsAnAdmin_SavesTheImageInTheWebRoot()
    {
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.PostAsync("/api/news/upload-cover", CollectorApi.ImageForm(CollectorApi.Png));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var url = (await response.JsonAsync()).GetProperty("url").GetString()!;
        Assert.StartsWith("/uploads/news/", url);
        Assert.Equal(CollectorApi.Png, await File.ReadAllBytesAsync(Path.Combine(Api.WebRoot, url.TrimStart('/'))));
    }

    [SqlServerFact]
    public async Task ProductBarcodes_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.GetAsync("/api/product-barcodes");

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task ProductBarcodes_WhenTheCallerIsAnAdmin_ListsAPairACollectorGave()
    {
        var barcode = CollectorApi.NewBarcode();
        var productId = await AnyProductIdAsync();
        await (await Collector.RegisterAsync(Api, "barcode-giver")).GiveBarcodeAsync(productId, barcode);
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.GetAsync($"/api/product-barcodes?search={barcode}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var pair = Assert.Single((await response.JsonAsync()).GetProperty("items").EnumerateArray());
        Assert.Equal(barcode, pair.GetProperty("barcode").GetString());
        Assert.Equal(productId, pair.GetProperty("productId").GetGuid());
        Assert.Equal(1, pair.GetProperty("collectors").GetInt32());
        Assert.False(pair.GetProperty("conflict").GetBoolean());
    }

    [SqlServerFact]
    public async Task RemoveProductBarcode_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var giver = await Collector.RegisterAsync(Api, "barcode-giver");
        var barcode = CollectorApi.NewBarcode();
        await giver.GiveBarcodeAsync(await AnyProductIdAsync(), barcode);

        // The collector who gave the pair removing it is the case that matters most.
        var response = await giver.Client.DeleteAsync($"/api/product-barcodes/{await PairIdAsync(barcode)}");

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task RemoveProductBarcode_WhenTheCallerIsAnAdmin_Returns204AndTheLookupNoLongerGivesIt()
    {
        var giver = await Collector.RegisterAsync(Api, "barcode-giver");
        var barcode = CollectorApi.NewBarcode();
        await giver.GiveBarcodeAsync(await AnyProductIdAsync(), barcode);
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.DeleteAsync($"/api/product-barcodes/{await PairIdAsync(barcode)}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var lookup = await giver.Client.GetAsync($"/api/products/barcode/{barcode}");
        Assert.Equal(HttpStatusCode.NotFound, lookup.StatusCode);
    }

    /// <summary>A live seeded catalog product, for a collector to give a barcode to.</summary>
    private async Task<Guid> AnyProductIdAsync()
    {
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Products.Where(p => !p.IsDeleted).OrderBy(p => p.Name).Select(p => p.Id).FirstAsync();
    }

    /// <summary>The id of the pair a collector recorded for <paramref name="barcode"/>.</summary>
    private async Task<Guid> PairIdAsync(string barcode)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.ProductBarcodes.Where(b => b.Barcode == barcode).Select(b => b.Id).SingleAsync();
    }

    [SqlServerFact]
    public async Task ProductRequestQueue_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.GetAsync("/api/product-requests?status=Pending");

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task ProductRequestQueue_WhenTheCallerIsAnAdmin_ListsAPendingRequest()
    {
        var requestId = await (await Collector.RegisterAsync(Api, "requester")).RequestProductAsync();
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.GetAsync("/api/product-requests?status=Pending");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(
            (await response.JsonAsync()).EnumerateArray(),
            request => request.GetProperty("id").GetGuid() == requestId);
    }

    [SqlServerFact]
    public async Task ApproveProductRequest_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var requester = await Collector.RegisterAsync(Api, "requester");
        var requestId = await requester.RequestProductAsync();

        // The requester approving their own request is the case that matters most.
        var response = await requester.Client.PatchAsJsonAsync($"/api/product-requests/{requestId}/approve", new { });

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task ApproveProductRequest_WhenTheCallerIsAnAdmin_ApprovesItAndCreatesTheProduct()
    {
        var requestId = await (await Collector.RegisterAsync(Api, "requester")).RequestProductAsync();
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.PatchAsJsonAsync($"/api/product-requests/{requestId}/approve", new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var request = await response.JsonAsync();
        Assert.Equal("Approved", request.GetProperty("status").GetString());
        var productId = request.GetProperty("resolvedProductId").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await Api.CreateClient().GetAsync($"/api/products/{productId}")).StatusCode);
    }

    [SqlServerFact]
    public async Task RejectProductRequest_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var requester = await Collector.RegisterAsync(Api, "requester");
        var requestId = await requester.RequestProductAsync();

        var response = await requester.Client.PatchAsJsonAsync($"/api/product-requests/{requestId}/reject", new { });

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task RejectProductRequest_WhenTheCallerIsAnAdmin_RejectsIt()
    {
        var requestId = await (await Collector.RegisterAsync(Api, "requester")).RequestProductAsync();
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.PatchAsJsonAsync(
            $"/api/product-requests/{requestId}/reject", new { adminNote = "Not a real product." });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Rejected", (await response.JsonAsync()).GetProperty("status").GetString());
    }

    [SqlServerFact]
    public async Task PrunePriceSnapshots_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.PostAsync("/api/admin/prices/prune?dryRun=false", content: null);

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    /// <summary>Without <c>dryRun</c> the prune only reports: deleting has to be asked for explicitly (#58).</summary>
    [SqlServerFact]
    public async Task PrunePriceSnapshots_WhenTheCallerIsAnAdmin_DefaultsToADryRunThatDeletesNothing()
    {
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.PostAsync("/api/admin/prices/prune", content: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.JsonAsync();
        Assert.True(report.GetProperty("dryRun").GetBoolean());
        Assert.Equal(0, report.GetProperty("deletedCount").GetInt32());
        Assert.True(report.GetProperty("totalCount").GetInt32() >= report.GetProperty("orphanCount").GetInt32());
        Assert.Equal(System.Text.Json.JsonValueKind.Array, report.GetProperty("sampleKeys").ValueKind);
    }

    /// <summary>A distillery profile: the founding year, the website and a Bulgarian description (#142).</summary>
    private static object DistilleryProfile(string about) => new
    {
        foundedYear = 1815,
        websiteUrl = "https://www.example.com",
        translations = new[] { new { languageCode = "bg", about } },
    };

    [SqlServerFact]
    public async Task GetDistilleryProfile_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var (distilleryId, _) = await CatalogData.SeedDistilleryAsync(Api);
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.GetAsync($"/api/distilleries/{distilleryId}/profile");

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task GetDistilleryProfile_WhenTheCallerIsAnAdmin_ReturnsEveryTranslation()
    {
        var (distilleryId, _) = await CatalogData.SeedDistilleryAsync(Api);
        var admin = await Collector.RegisterAdminAsync(Api, "admin");
        await CollectorApi.AssertSucceededAsync(
            await admin.Client.PutAsJsonAsync($"/api/distilleries/{distilleryId}/profile", DistilleryProfile("Описание.")));

        var response = await admin.Client.GetAsync($"/api/distilleries/{distilleryId}/profile");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await response.JsonAsync();
        Assert.Equal(1815, profile.GetProperty("foundedYear").GetInt32());
        var translation = Assert.Single(profile.GetProperty("translations").EnumerateArray());
        Assert.Equal("bg", translation.GetProperty("languageCode").GetString());
        Assert.Equal("Описание.", translation.GetProperty("about").GetString());
    }

    [SqlServerFact]
    public async Task UpdateDistilleryProfile_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var (distilleryId, _) = await CatalogData.SeedDistilleryAsync(Api);
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.PutAsJsonAsync(
            $"/api/distilleries/{distilleryId}/profile", DistilleryProfile("Not allowed."));

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task UpdateDistilleryProfile_WhenTheCallerIsAnAdmin_ShowsItOnThePage()
    {
        var (distilleryId, _) = await CatalogData.SeedDistilleryAsync(Api);
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.PutAsJsonAsync(
            $"/api/distilleries/{distilleryId}/profile", DistilleryProfile("Дестилерия на Айла."));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await (await Api.CreateClient().GetAsync($"/api/distilleries/{distilleryId}?lang=bg")).JsonAsync();
        Assert.Equal("Дестилерия на Айла.", page.GetProperty("about").GetString());
        Assert.Equal("https://www.example.com", page.GetProperty("websiteUrl").GetString());
    }

    [SqlServerFact]
    public async Task AddDistilleryPhoto_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var (distilleryId, _) = await CatalogData.SeedDistilleryAsync(Api);
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.PostAsync(
            $"/api/distilleries/{distilleryId}/photos", CollectorApi.ImageForm(CollectorApi.Png));

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task AddDistilleryPhoto_WhenTheCallerIsAnAdmin_SavesItAsTheHeader()
    {
        var (distilleryId, _) = await CatalogData.SeedDistilleryAsync(Api);
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.PostAsync(
            $"/api/distilleries/{distilleryId}/photos", CollectorApi.ImageForm(CollectorApi.Png));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var photo = await response.JsonAsync();
        Assert.True(photo.GetProperty("isPrimary").GetBoolean());
        var url = photo.GetProperty("url").GetString()!;
        Assert.StartsWith("/uploads/distilleries/", url);
        Assert.Equal(CollectorApi.Png, await File.ReadAllBytesAsync(Path.Combine(Api.WebRoot, url.TrimStart('/'))));
    }

    [SqlServerFact]
    public async Task DeleteDistilleryPhoto_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var (distilleryId, _) = await CatalogData.SeedDistilleryAsync(Api);
        var photoId = await CatalogData.AddDistilleryPhotoAsync(await Collector.RegisterAdminAsync(Api, "admin"), distilleryId);
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.DeleteAsync($"/api/distilleries/{distilleryId}/photos/{photoId}");

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task DeleteDistilleryPhoto_WhenTheCallerIsAnAdmin_Returns204AndRemovesItsFile()
    {
        var (distilleryId, _) = await CatalogData.SeedDistilleryAsync(Api);
        var admin = await Collector.RegisterAdminAsync(Api, "admin");
        var photoId = await CatalogData.AddDistilleryPhotoAsync(admin, distilleryId);
        var page = await (await Api.CreateClient().GetAsync($"/api/distilleries/{distilleryId}")).JsonAsync();
        var url = page.GetProperty("photos")[0].GetProperty("url").GetString()!;

        var response = await admin.Client.DeleteAsync($"/api/distilleries/{distilleryId}/photos/{photoId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(File.Exists(Path.Combine(Api.WebRoot, url.TrimStart('/'))));
        var after = await (await Api.CreateClient().GetAsync($"/api/distilleries/{distilleryId}")).JsonAsync();
        Assert.Empty(after.GetProperty("photos").EnumerateArray());
    }

    [SqlServerFact]
    public async Task ReorderDistilleryPhotos_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var (distilleryId, _) = await CatalogData.SeedDistilleryAsync(Api);
        var photoId = await CatalogData.AddDistilleryPhotoAsync(await Collector.RegisterAdminAsync(Api, "admin"), distilleryId);
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.PutAsJsonAsync(
            $"/api/distilleries/{distilleryId}/photos/order", new { photoIds = new[] { photoId } });

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task ReorderDistilleryPhotos_WhenTheCallerIsAnAdmin_MakesTheFirstTheHeader()
    {
        var (distilleryId, _) = await CatalogData.SeedDistilleryAsync(Api);
        var admin = await Collector.RegisterAdminAsync(Api, "admin");
        var first = await CatalogData.AddDistilleryPhotoAsync(admin, distilleryId);
        var second = await CatalogData.AddDistilleryPhotoAsync(admin, distilleryId);

        var response = await admin.Client.PutAsJsonAsync(
            $"/api/distilleries/{distilleryId}/photos/order", new { photoIds = new[] { second, first } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await (await Api.CreateClient().GetAsync($"/api/distilleries/{distilleryId}")).JsonAsync();
        var header = page.GetProperty("photos")[0];
        Assert.Equal(second, header.GetProperty("id").GetGuid());
        Assert.True(header.GetProperty("isPrimary").GetBoolean());
    }

    /// <summary>A full edit of a seeded product (#126): every field, as the edit form sends it.</summary>
    private static object ProductEdit(string name) => new { name, category = "Rum", country = "Barbados", volumeMl = 700 };

    [SqlServerFact]
    public async Task GetProductForEdit_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var productId = await CatalogData.SeedProductAsync(Api);
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.GetAsync($"/api/products/{productId}/edit");

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task GetProductForEdit_WhenTheCallerIsAnAdmin_ReturnsTheStoredFields()
    {
        var productId = await CatalogData.SeedProductAsync(Api);
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.GetAsync($"/api/products/{productId}/edit");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var product = await response.JsonAsync();
        Assert.Equal(productId, product.GetProperty("id").GetGuid());
        Assert.Equal("Rum", product.GetProperty("category").GetString());
        Assert.Equal("Approved", product.GetProperty("origin").GetString());
    }

    [SqlServerFact]
    public async Task UpdateProduct_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var productId = await CatalogData.SeedProductAsync(Api);
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.PutAsJsonAsync($"/api/products/{productId}", ProductEdit("Not allowed"));

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task UpdateProduct_WhenTheCallerIsAnAdmin_ShowsTheNewFieldsOnTheProductPage()
    {
        var productId = await CatalogData.SeedProductAsync(Api);
        var admin = await Collector.RegisterAdminAsync(Api, "admin");
        var name = CollectorApi.UniqueName("corrected");

        var response = await admin.Client.PutAsJsonAsync($"/api/products/{productId}", ProductEdit(name));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(name, (await response.JsonAsync()).GetProperty("name").GetString());
        var page = await (await Api.CreateClient().GetAsync($"/api/products/{productId}")).JsonAsync();
        Assert.Equal(name, page.GetProperty("name").GetString());
        Assert.Equal("Barbados", page.GetProperty("country").GetString());
    }

    [SqlServerFact]
    public async Task SetProductImage_WhenTheCallerIsNotAnAdmin_Returns403AndKeepsTheImage()
    {
        var productId = await CatalogData.SeedProductAsync(Api);
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.PostAsync($"/api/products/{productId}/image", CollectorApi.ImageForm(CollectorApi.Png));

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
        var page = await (await Api.CreateClient().GetAsync($"/api/products/{productId}")).JsonAsync();
        Assert.Equal(CatalogData.ProductImageUrl, page.GetProperty("imageUrl").GetString());
    }

    [SqlServerFact]
    public async Task SetProductImage_WhenTheCallerIsAnAdmin_GivesTheProductTheUploadedImage()
    {
        var productId = await CatalogData.SeedProductAsync(Api);
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.PostAsync($"/api/products/{productId}/image", CollectorApi.ImageForm(CollectorApi.Png));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var url = (await response.JsonAsync()).GetProperty("imageUrl").GetString()!;
        Assert.StartsWith("/uploads/products/", url);
        var page = await (await Api.CreateClient().GetAsync($"/api/products/{productId}")).JsonAsync();
        Assert.Equal(url, page.GetProperty("imageUrl").GetString());
    }

    [SqlServerFact]
    public async Task RemoveProductImage_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var productId = await CatalogData.SeedProductAsync(Api);
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.DeleteAsync($"/api/products/{productId}/image");

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    [SqlServerFact]
    public async Task RemoveProductImage_WhenTheCallerIsAnAdmin_TakesTheImageOffTheProduct()
    {
        var productId = await CatalogData.SeedProductAsync(Api);
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.DeleteAsync($"/api/products/{productId}/image");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await (await Api.CreateClient().GetAsync($"/api/products/{productId}")).JsonAsync();
        Assert.Equal(JsonValueKind.Null, page.GetProperty("imageUrl").ValueKind);
    }

    [SqlServerFact]
    public async Task MergeProduct_WhenTheCallerIsNotAnAdmin_Returns403AndMovesNothing()
    {
        var duplicateId = await CatalogData.SeedProductAsync(Api);
        var targetId = await CatalogData.SeedProductAsync(Api);
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.PostAsJsonAsync(
            $"/api/products/{duplicateId}/merge", new { targetProductId = targetId, dryRun = false });

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
        Assert.Equal(HttpStatusCode.OK, (await Api.CreateClient().GetAsync($"/api/products/{duplicateId}")).StatusCode);
    }

    /// <summary>
    /// A collector's bottle of the duplicate moves to the product that stays, with the barcode it taught the duplicate
    /// (#49): the duplicate's page answers 404, and a lookup of that barcode now finds the product that stays.
    /// </summary>
    [SqlServerFact]
    public async Task MergeProduct_WhenTheCallerIsAnAdmin_MovesTheBottlesAndBarcodesToTheProductThatStays()
    {
        var duplicateId = await CatalogData.SeedProductAsync(Api);
        var targetId = await CatalogData.SeedProductAsync(Api);
        var collector = await Collector.RegisterAsync(Api, "collector");
        var barcode = CollectorApi.NewBarcode();
        await collector.GiveBarcodeAsync(duplicateId, barcode);
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.PostAsJsonAsync(
            $"/api/products/{duplicateId}/merge", new { targetProductId = targetId, dryRun = false });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var counts = await response.JsonAsync();
        Assert.False(counts.GetProperty("dryRun").GetBoolean());
        Assert.Equal(1, counts.GetProperty("bottlesMoved").GetInt32());
        Assert.Equal(1, counts.GetProperty("barcodesMoved").GetInt32());

        await CollectorApi.AssertRefusedAsync(await Api.CreateClient().GetAsync($"/api/products/{duplicateId}"), HttpStatusCode.NotFound);
        var target = await (await Api.CreateClient().GetAsync($"/api/products/{targetId}")).JsonAsync();
        Assert.Equal(1, target.GetProperty("ownersCount").GetInt32());
        var lookup = await (await collector.Client.GetAsync($"/api/products/barcode/{barcode}")).JsonAsync();
        Assert.Equal(targetId, lookup.GetProperty("product").GetProperty("id").GetGuid());
    }

    [SqlServerFact]
    public async Task AdminCancelAuction_WhenTheCallerIsNotAnAdmin_Returns403()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());
        var collector = await Collector.RegisterAsync(Api, "collector");

        var response = await collector.Client.PostAsync($"/api/auctions/{auctionId}/admin-cancel", content: null);

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.Forbidden);
    }

    /// <summary>An admin takes down a running auction even with bids (#215): it ends, and the seller and the bidder are told.</summary>
    [SqlServerFact]
    public async Task AdminCancelAuction_WhenTheCallerIsAnAdmin_CancelsTheAuctionAndTellsSellerAndBidders()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var bidder = await Collector.RegisterAsync(Api, "bidder");
        var auctionId = await seller.StartAuctionAsync(await seller.AddBottleAsync());
        await bidder.BidAsync(auctionId, 100m);
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.PostAsync($"/api/auctions/{auctionId}/admin-cancel", content: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auction = await response.JsonAsync();
        Assert.Equal("Cancelled", auction.GetProperty("status").GetString());
        Assert.True(auction.GetProperty("cancelledByAdmin").GetBoolean());
        Assert.Single(await seller.NotificationsAsync("AuctionCancelled"));
        Assert.Single(await bidder.NotificationsAsync("AuctionCancelled"));
    }
}
