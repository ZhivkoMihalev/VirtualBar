using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using VirtualBar.HttpTests.Support;

namespace VirtualBar.HttpTests.WishList;

/// <summary>
/// The image of a wish (#297). A wish used to store any address, and every collector who opened the marketplace's wishes
/// loaded it, so its owner learned who looked and when. Only an image uploaded for a wish is accepted now.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class WishImageTests(ApiHosts hosts)
{
    private ApiFactory Api => hosts.ConfirmationOff;

    [SqlServerFact]
    public async Task AddWish_WhenTheImageIsAnOutsideAddress_Returns400AndStoresNothing()
    {
        var collector = await Collector.RegisterAsync(Api, "wisher");

        var response = await collector.Client.PostAsJsonAsync(
            "/api/wishlist", new { category = "Rum", imageUrl = "https://example.com/any.png" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(string.IsNullOrEmpty((await response.JsonAsync()).GetProperty("error").GetString()));
        Assert.Empty(await WishesAsync(collector));
    }

    [SqlServerFact]
    public async Task AddWish_WhenTheImageWasUploadedForIt_ShowsItToEveryCollector()
    {
        var collector = await Collector.RegisterAsync(Api, "wisher");
        using var form = new MultipartFormDataContent();
        var image = new ByteArrayContent([1, 2, 3]);
        image.Headers.ContentType = new MediaTypeHeaderValue("image/webp");
        form.Add(image, "file", "wish.webp");
        var upload = await collector.Client.PostAsync("/api/wishlist/image", form);
        await CollectorApi.AssertSucceededAsync(upload);
        var url = (await upload.JsonAsync()).GetProperty("url").GetString();

        var response = await collector.Client.PostAsJsonAsync("/api/wishlist", new { category = "Rum", imageUrl = url });

        await CollectorApi.AssertSucceededAsync(response);
        var id = (await response.JsonAsync()).GetProperty("id").GetGuid();
        var other = await Collector.RegisterAsync(Api, "reader");
        var all = await other.Client.GetAsync("/api/wishlist/all");
        await CollectorApi.AssertSucceededAsync(all);
        var shown = (await all.JsonAsync()).EnumerateArray().Single(wish => wish.GetProperty("id").GetGuid() == id);
        Assert.Equal(url, shown.GetProperty("imageUrl").GetString());
    }

    private static async Task<List<JsonElement>> WishesAsync(Collector collector)
    {
        var response = await collector.Client.GetAsync("/api/wishlist");
        await CollectorApi.AssertSucceededAsync(response);
        return (await response.JsonAsync()).EnumerateArray().ToList();
    }
}
