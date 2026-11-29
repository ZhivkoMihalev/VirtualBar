using VirtualBar.Infrastructure.Storage;

namespace VirtualBar.Tests.Services;

/// <summary>
/// <see cref="UploadFolder.IsFileUrl"/>: the check that an image address is a file uploaded here, straight under its
/// folder, which a product request's approval needs for the image it gives the product (#126).
/// </summary>
public sealed class UploadFolderTests
{
    [Theory]
    [InlineData("/uploads/products/3f2b.png")]
    [InlineData("/uploads/products/a.webp")]
    public void IsFileUrl_WhenTheUrlNamesAFileStraightUnderTheFolder_ReturnsTrue(string url) =>
        Assert.True(UploadFolder.IsFileUrl("products", url));

    [Theory]
    [InlineData("https://images.example.test/product.png")]
    [InlineData("/uploads/bottles/3f2b.png")]
    [InlineData("/uploads/products")]
    [InlineData("/uploads/products/")]
    [InlineData("/uploads/products/deeper/3f2b.png")]
    [InlineData("/uploads/products/..\\avatars\\x.png")]
    [InlineData("/uploads/products/c:x.png")]
    [InlineData("/uploads/products/.")]
    [InlineData("/uploads/products/..")]
    public void IsFileUrl_WhenTheUrlIsAnythingElse_ReturnsFalse(string url) =>
        Assert.False(UploadFolder.IsFileUrl("products", url));
}
