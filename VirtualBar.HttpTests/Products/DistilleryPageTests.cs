using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.HttpTests.Support;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.HttpTests.Products;

/// <summary>
/// The public distillery page (#129), <c>GET /api/distilleries/{id}</c>, and its product list,
/// <c>GET /api/products/browse?distilleryId=</c>, on SQL Server: anyone may open both, the page is the same for a
/// visitor and a collector, and every bottle of the distillery counts, linked to a catalog product or typed by hand.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class DistilleryPageTests(ApiHosts hosts)
{
    private ApiFactory Api => hosts.ConfirmationOff;

    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetDistillery_ReturnsTheDistilleryAndTheNumbersOfAllItsBottles(bool loggedIn)
    {
        var (distilleryId, name, productId) = await SeedDistilleryWithProductAsync();
        var owner = await Collector.RegisterAsync(Api, "distillery-owner");
        var linked = await AddBottleAsync(owner, distilleryId, productId);
        var typedByHand = await AddBottleAsync(owner, distilleryId, productId: null);
        await owner.ListForSaleAsync(typedByHand);
        await (await Collector.RegisterAsync(Api, "distillery-reviewer")).AddReviewAsync(linked);

        var client = loggedIn ? (await Collector.RegisterAsync(Api, "distillery-viewer")).Client : Api.CreateClient();
        var response = await client.GetAsync($"/api/distilleries/{distilleryId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.JsonAsync();
        Assert.Equal(distilleryId, page.GetProperty("id").GetGuid());
        Assert.Equal(name, page.GetProperty("name").GetString());
        Assert.Equal("Scotland", page.GetProperty("country").GetString());
        Assert.Equal("Islay", page.GetProperty("region").GetString());
        Assert.Equal(new[] { "Rum" }, page.GetProperty("categories").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal(1, page.GetProperty("productsCount").GetInt32());
        Assert.Equal(88, page.GetProperty("averageScore").GetDouble());
        Assert.Equal(1, page.GetProperty("reviewsCount").GetInt32());
        Assert.Empty(page.GetProperty("topFlavors").EnumerateArray());
        Assert.Equal(1, page.GetProperty("ownersCount").GetInt32());
        var topOwner = Assert.Single(page.GetProperty("owners").EnumerateArray());
        Assert.Equal(owner.Id, topOwner.GetProperty("userId").GetGuid());
        Assert.Equal(JsonValueKind.String, topOwner.GetProperty("displayName").ValueKind);
        Assert.True(topOwner.TryGetProperty("avatarUrl", out _));
        Assert.Equal(2, topOwner.GetProperty("bottleCount").GetInt32());
        Assert.Equal(1, page.GetProperty("listingsCount").GetInt32());
    }

    [SqlServerFact]
    public async Task GetDistillery_WhenDistilleryUnknown_Returns404()
    {
        var response = await Api.CreateClient().GetAsync($"/api/distilleries/{Guid.NewGuid()}");

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.NotFound);
    }

    [SqlServerTheory]
    [InlineData("Name")]
    [InlineData("Relevance")]
    [InlineData("TopRated")]
    [InlineData("MostReviewed")]
    [InlineData("Popular")]
    [InlineData("ForSale")]
    public async Task Browse_WithDistilleryId_ListsOnlyItsProducts(string sort)
    {
        var (distilleryId, name, productId) = await SeedDistilleryWithProductAsync();

        var response = await Api.CreateClient().GetAsync(
            $"/api/products/browse?distilleryId={distilleryId}&sort={sort}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.JsonAsync();
        var card = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(productId, card.GetProperty("id").GetGuid());
        Assert.Equal(distilleryId, card.GetProperty("distilleryId").GetGuid());
        Assert.Equal(name, card.GetProperty("distilleryName").GetString());
        Assert.False(page.GetProperty("hasMore").GetBoolean());
    }

    [SqlServerFact]
    public async Task Browse_WhenDistilleryUnknown_Returns404()
    {
        var response = await Api.CreateClient().GetAsync($"/api/products/browse?distilleryId={Guid.NewGuid()}");

        await CollectorApi.AssertRefusedAsync(response, HttpStatusCode.NotFound);
    }

    /// <summary>A bottle of the distillery, linked to <paramref name="productId"/> or typed by hand.</summary>
    private static async Task<Guid> AddBottleAsync(Collector collector, Guid distilleryId, Guid? productId) =>
        await CollectorApi.IdAsync(await collector.Client.PostAsJsonAsync("/api/bottles", new
        {
            // A name of its own, so a bottle typed by hand never matches the product's key and stays unlinked.
            name = CollectorApi.UniqueName("distillery bottle"),
            category = "Rum",
            distilleryId,
            productId,
        }));

    /// <summary>
    /// A new distillery with one catalog product. Both go straight into the app's database: the seeder is the only
    /// source of distilleries, and no endpoint creates a product without the admin request flow.
    /// </summary>
    private async Task<(Guid DistilleryId, string Name, Guid ProductId)> SeedDistilleryWithProductAsync()
    {
        var name = CollectorApi.UniqueName("distillery");
        var distillery = new Distillery
        {
            Name = name,
            Country = "Scotland",
            Region = "Islay",
            Categories = [new DistilleryCategory { Category = SpiritCategory.Rum }],
        };
        var product = new Product
        {
            Name = CollectorApi.UniqueName("distillery product"),
            Distillery = distillery,
            Category = SpiritCategory.Rum,
            CanonicalKey = name,
            Origin = ProductOrigin.Approved,
        };

        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Products.Add(product);
        await db.SaveChangesAsync();

        return (distillery.Id, name, product.Id);
    }
}
