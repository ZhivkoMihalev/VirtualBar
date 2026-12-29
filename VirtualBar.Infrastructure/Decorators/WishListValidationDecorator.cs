using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.WishList;
using VirtualBar.Application.Interfaces;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;
using VirtualBar.Infrastructure.Storage;

namespace VirtualBar.Infrastructure.Decorators;

public sealed class WishListValidationDecorator(
    IWishListService inner,
    AppDbContext db,
    ICurrentUser currentUser) : IWishListService
{
    public async Task<Result<List<WishListItemDto>>> GetWishListAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return await inner.GetWishListAsync(cancellationToken);
    }

    public async Task<Result<List<PublicWishListItemDto>>> GetAllAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return await inner.GetAllAsync(cancellationToken);
    }

    public async Task<Result<WishListItemDto>> AddItemAsync(AddWishListItemRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (request.DistilleryId is null && request.Category is null && request.ProductId is null)
            return Result<WishListItemDto>.Fail("At least one matching criterion (product, distillery or category) is required.");

        // Every collector who opens the marketplace's wishes loads the image, so an address outside the site would let its
        // owner learn who looked and when (#297).
        if (request.ImageUrl is string imageUrl && !UploadFolder.IsFileUrl(WishListService.ImageFolder, imageUrl))
            return Result<WishListItemDto>.Fail("The image must be an image uploaded for a wish.");

        if (request.DistilleryId is Guid distilleryId)
        {
            var distilleryExists = await db.Distilleries
                .AnyAsync(d => d.Id == distilleryId && !d.IsDeleted, cancellationToken);
            if (!distilleryExists)
                return Result<WishListItemDto>.NotFound("Distillery not found.");
        }

        if (request.ProductId is Guid productId)
        {
            var productExists = await db.Products
                .AnyAsync(p => p.Id == productId && !p.IsDeleted, cancellationToken);
            if (!productExists)
                return Result<WishListItemDto>.NotFound("Product not found.");
        }

        return await inner.AddItemAsync(request, cancellationToken);
    }

    public async Task<Result<string>> UploadImageAsync(IFormFile file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (file == null || file.Length == 0)
            return Result<string>.Fail("File is required.");

        if (!ImageUploadTypes.IsAllowed(file.ContentType))
            return Result<string>.Fail($"Only {ImageUploadTypes.AllowedFormatsLabel} images are allowed.");

        const long maxBytes = 5 * 1024 * 1024;
        if (file.Length > maxBytes)
            return Result<string>.Fail("File size must not exceed 5 MB.");

        return await inner.UploadImageAsync(file, cancellationToken);
    }

    public async Task<Result<bool>> RemoveItemAsync(Guid itemId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var item = await db.WishListItems.FirstOrDefaultAsync(w => w.Id == itemId && !w.IsDeleted, cancellationToken);

        if (item is null)
            return Result<bool>.NotFound("Wish list item not found.");

        if (item.UserId != currentUser.UserId)
            return Result<bool>.Forbidden("Forbidden.");

        return await inner.RemoveItemAsync(itemId, cancellationToken);
    }
}
