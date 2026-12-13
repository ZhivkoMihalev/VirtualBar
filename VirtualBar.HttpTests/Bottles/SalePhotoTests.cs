using System.Net;
using System.Net.Http.Json;
using VirtualBar.HttpTests.Support;

namespace VirtualBar.HttpTests.Bottles;

/// <summary>
/// A sale shows the bottle (#237): a bottle is listed only with a photo, and the last photo of a bottle for sale stays.
/// Each refusal is a <c>409</c> with <c>{ error, reason: "PhotoRequired" }</c>, which the bottle panel translates.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SalePhotoTests(ApiHosts hosts)
{
    private ApiFactory Api => hosts.ConfirmationOff;

    [SqlServerFact]
    public async Task ListForSale_WhenTheBottleHasNoPhoto_Returns409WithThePhotoRequiredReason()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var bottleId = await seller.AddBottleAsync();

        var response = await seller.Client.PostAsJsonAsync(
            $"/api/bottles/{bottleId}/list-for-sale", new { askingPrice = 120m, currency = "EUR" });

        await AssertPhotoRequiredAsync(response);
    }

    [SqlServerFact]
    public async Task DeleteImage_WhenItIsTheLastPhotoOfABottleForSale_Returns409AndKeepsIt()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var bottleId = await seller.AddBottleAsync();
        await seller.ListForSaleAsync(bottleId);
        var photoId = Assert.Single(await ImagesAsync(seller, bottleId)).Id;

        var response = await seller.Client.DeleteAsync($"/api/bottles/{bottleId}/images/{photoId}");

        await AssertPhotoRequiredAsync(response);
        Assert.Equal(photoId, Assert.Single(await ImagesAsync(seller, bottleId)).Id);
    }

    /// <summary>With a second photo the cover can go, and the second one becomes the cover (#236).</summary>
    [SqlServerFact]
    public async Task DeleteImage_WhenTheCoverOfABottleForSaleWithTwoPhotosIsDeleted_MakesTheOtherTheCover()
    {
        var seller = await Collector.RegisterAsync(Api, "seller");
        var bottleId = await seller.AddBottleAsync();
        await seller.ListForSaleAsync(bottleId);
        var otherId = await seller.UploadPhotoAsync(bottleId);
        var coverId = (await ImagesAsync(seller, bottleId)).Single(i => i.IsPrimary).Id;

        var response = await seller.Client.DeleteAsync($"/api/bottles/{bottleId}/images/{coverId}");

        await CollectorApi.AssertSucceededAsync(response);
        var remaining = Assert.Single(await ImagesAsync(seller, bottleId));
        Assert.Equal((otherId, true), (remaining.Id, remaining.IsPrimary));
    }

    private static async Task AssertPhotoRequiredAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.JsonAsync();
        Assert.Equal("PhotoRequired", body.GetProperty("reason").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
    }

    private static async Task<List<(Guid Id, bool IsPrimary)>> ImagesAsync(Collector collector, Guid bottleId)
    {
        var response = await collector.Client.GetAsync($"/api/bottles/{bottleId}");
        await CollectorApi.AssertSucceededAsync(response);
        return (await response.JsonAsync()).GetProperty("images").EnumerateArray()
            .Select(i => (i.GetProperty("id").GetGuid(), i.GetProperty("isPrimary").GetBoolean()))
            .ToList();
    }
}
