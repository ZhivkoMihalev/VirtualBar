using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.HttpTests.Support;
using VirtualBar.Infrastructure.Migrations;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.HttpTests.WishList;

/// <summary>
/// The data fix of #297 (<see cref="ClearOutsideWishImages"/>), run on SQL Server against wishes whose image it must
/// clear or keep. Its T-SQL runs on deploy against production data, and the throwaway database only ever sees it on an
/// empty table, so these tests write the wishes straight into the database (the API no longer stores such addresses),
/// run the migration's own SQL and read them back.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class WishImageCleanupTests(ApiHosts hosts)
{
    private ApiFactory Api => hosts.ConfirmationOff;

    [SqlServerTheory]
    [InlineData("https://tracker.example/pixel.png")]
    [InlineData("//tracker.example/pixel.png")]
    [InlineData("data:image/png;base64,iVBORw0KGgo=")]
    [InlineData("/uploads/bottles/someone-else.png")]
    [InlineData("/uploads/wishlist/../bottles/a.png")]
    [InlineData("/uploads/wishlist/nested/image.png")]
    [InlineData("/uploads/wishlist/a\\b.png")]
    [InlineData("/uploads/wishlist/")]
    [InlineData("")]
    public async Task Cleanup_WhenTheImageIsNotAWishUpload_ClearsItAndKeepsTheWish(string imageUrl)
    {
        var id = await SeedWishAsync(imageUrl);

        await RunCleanupAsync();

        var wish = await WishAsync(id);
        Assert.Null(wish.ImageUrl);
        Assert.False(wish.IsDeleted);
        Assert.Equal("Lagavulin 16", wish.BottleName);
        Assert.Equal(SpiritCategory.Whisky, wish.Category);
    }

    [SqlServerFact]
    public async Task Cleanup_WhenTheWishWasRemoved_ClearsItsOutsideImageToo()
    {
        var id = await SeedWishAsync("https://tracker.example/pixel.png", isDeleted: true);

        await RunCleanupAsync();

        var wish = await WishAsync(id);
        Assert.Null(wish.ImageUrl);
        Assert.True(wish.IsDeleted);
    }

    [SqlServerFact]
    public async Task Cleanup_KeepsAnUploadedImageAndLeavesAWishWithoutOneAlone()
    {
        var upload = $"/uploads/wishlist/{Guid.NewGuid()}.webp";
        var withUpload = await SeedWishAsync(upload);
        var withoutImage = await SeedWishAsync(imageUrl: null);
        var before = await WishAsync(withoutImage);

        await RunCleanupAsync();

        Assert.Equal(upload, (await WishAsync(withUpload)).ImageUrl);
        Assert.Equal(before.UpdatedAt, (await WishAsync(withoutImage)).UpdatedAt);
    }

    private async Task<Guid> SeedWishAsync(string? imageUrl, bool isDeleted = false)
    {
        var collector = await Collector.RegisterAsync(Api, "wisher");
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var wish = new WishListItem
        {
            UserId = collector.Id,
            BottleName = "Lagavulin 16",
            Category = SpiritCategory.Whisky,
            ImageUrl = imageUrl,
            IsDeleted = isDeleted,
        };
        db.WishListItems.Add(wish);
        await db.SaveChangesAsync();
        return wish.Id;
    }

    private async Task<WishListItem> WishAsync(Guid id)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.WishListItems.AsNoTracking().SingleAsync(w => w.Id == id);
    }

    private async Task RunCleanupAsync()
    {
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlRawAsync(ClearOutsideWishImages.CleanupSql);
    }
}
