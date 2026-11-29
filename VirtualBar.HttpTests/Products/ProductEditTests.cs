using System.Net;
using System.Net.Http.Json;
using VirtualBar.HttpTests.Support;

namespace VirtualBar.HttpTests.Products;

/// <summary>
/// An admin's corrections to the catalog (#126) on the wire: the <c>{ error, reason }</c> a duplicate edit answers, which
/// the edit form reads to offer the merge, and a merge that is a dry run unless the request says otherwise.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ProductEditTests(ApiHosts hosts)
{
    private ApiFactory Api => hosts.ConfirmationOff;

    [SqlServerFact]
    public async Task UpdateProduct_WhenAnotherLiveProductHasTheFields_Returns409WithTheDuplicateReason()
    {
        var admin = await Collector.RegisterAdminAsync(Api, "admin");
        var edit = new { name = CollectorApi.UniqueName("product"), category = "Rum", volumeMl = 700 };
        var first = await CatalogData.SeedProductAsync(Api);
        await CollectorApi.AssertSucceededAsync(await admin.Client.PutAsJsonAsync($"/api/products/{first}", edit));
        var second = await CatalogData.SeedProductAsync(Api);

        var response = await admin.Client.PutAsJsonAsync($"/api/products/{second}", edit);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.JsonAsync();
        Assert.Equal("DuplicateProduct", body.GetProperty("reason").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
    }

    [SqlServerFact]
    public async Task MergeProduct_WhenTheRequestDoesNotSayDryRun_OnlyCountsAndChangesNothing()
    {
        var duplicateId = await CatalogData.SeedProductAsync(Api);
        var targetId = await CatalogData.SeedProductAsync(Api);
        var collector = await Collector.RegisterAsync(Api, "collector");
        await collector.GiveBarcodeAsync(duplicateId, CollectorApi.NewBarcode());
        var admin = await Collector.RegisterAdminAsync(Api, "admin");

        var response = await admin.Client.PostAsJsonAsync($"/api/products/{duplicateId}/merge", new { targetProductId = targetId });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var counts = await response.JsonAsync();
        Assert.True(counts.GetProperty("dryRun").GetBoolean());
        Assert.Equal(1, counts.GetProperty("bottlesMoved").GetInt32());
        var duplicate = await (await Api.CreateClient().GetAsync($"/api/products/{duplicateId}")).JsonAsync();
        Assert.Equal(1, duplicate.GetProperty("ownersCount").GetInt32());
    }
}
