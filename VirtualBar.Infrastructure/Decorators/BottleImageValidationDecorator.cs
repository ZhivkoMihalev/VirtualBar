using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Bottles;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;
using VirtualBar.Infrastructure.Storage;

namespace VirtualBar.Infrastructure.Decorators;

public sealed class BottleImageValidationDecorator(
    BottleImageService inner,
    AppDbContext db,
    ICurrentUser currentUser) : IBottleImageService
{
    /// <summary>The refusal to remove the last photo of a bottle that is being sold (#237).</summary>
    public const string PhotoRequiredMessage = "A bottle for sale or on auction keeps at least one photo.";

    public async Task<Result<BottleImageDto>> AddImageAsync(Guid bottleId, IFormFile file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (file is null || file.Length == 0)
            return Result<BottleImageDto>.Fail("No file provided.");

        if (!ImageUploadTypes.IsAllowed(file.ContentType))
            return Result<BottleImageDto>.Fail($"Only {ImageUploadTypes.AllowedFormatsLabel} images are allowed.");

        if (file.Length > 10 * 1024 * 1024)
            return Result<BottleImageDto>.Fail("Image must be under 10 MB.");

        var bottle = await db.Bottles.FirstOrDefaultAsync(b => b.Id == bottleId && !b.IsDeleted, cancellationToken);
        if (bottle is null)
            return Result<BottleImageDto>.NotFound("Bottle not found.");

        if (bottle.UserId != currentUser.UserId)
            return Result<BottleImageDto>.Forbidden("Forbidden.");

        return await inner.AddImageAsync(bottleId, file, cancellationToken);
    }

    public async Task<Result<bool>> DeleteImageAsync(Guid bottleId, Guid imageId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Matched on the bottle too: an image of another bottle, even one the caller owns, answers like a missing one,
        // so the route can never delete an image it does not name (#72).
        var image = await db.BottleImages.FirstOrDefaultAsync(
            i => i.Id == imageId && i.BottleId == bottleId && !i.IsDeleted, cancellationToken);
        if (image is null)
            return Result<bool>.NotFound("Image not found.");

        var bottle = await db.Bottles.FirstOrDefaultAsync(b => b.Id == image.BottleId && !b.IsDeleted, cancellationToken);
        if (bottle is null)
            return Result<bool>.NotFound("Bottle not found.");

        if (bottle.UserId != currentUser.UserId)
            return Result<bool>.Forbidden("Forbidden.");

        // A sale shows the bottle (#237): the last photo of a bottle for sale or in a running auction's lot stays.
        var isLastPhoto = !await db.BottleImages.AnyAsync(
            i => i.BottleId == bottleId && i.Id != imageId && !i.IsDeleted, cancellationToken);

        if (isLastPhoto && (bottle.IsForSale || await IsOnAuctionAsync(bottleId, cancellationToken)))
            return Result<bool>.Conflict(PhotoRequiredMessage, BottleErrorReasons.PhotoRequired);

        return await inner.DeleteImageAsync(bottleId, imageId, cancellationToken);
    }

    public async Task<Result<BottleImageDto>> LinkImageAsync(Guid bottleId, LinkImageRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // The request names a catalog product, never an address (#131): a body without one, such as an old client's
        // { url }, is refused before anything is read or stored.
        if (request.ProductId is not Guid productId)
            return Result<BottleImageDto>.Fail("Product is required.");

        var bottle = await db.Bottles.FirstOrDefaultAsync(b => b.Id == bottleId && !b.IsDeleted, cancellationToken);
        if (bottle is null)
            return Result<BottleImageDto>.NotFound("Bottle not found.");

        if (bottle.UserId != currentUser.UserId)
            return Result<BottleImageDto>.Forbidden("Forbidden.");

        var product = await db.Products
            .Where(p => p.Id == productId && !p.IsDeleted)
            .Select(p => new { p.ImageUrl })
            .FirstOrDefaultAsync(cancellationToken);
        if (product is null)
            return Result<BottleImageDto>.NotFound("Product not found.");

        if (string.IsNullOrWhiteSpace(product.ImageUrl))
            return Result<BottleImageDto>.Fail("The product has no image.");

        return await inner.LinkImageAsync(bottleId, request, cancellationToken);
    }

    /// <summary>Whether a bottle of the entry is in the lot of a running auction.</summary>
    private Task<bool> IsOnAuctionAsync(Guid bottleId, CancellationToken cancellationToken) =>
        db.AuctionItems.AnyAsync(
            i => i.BottleId == bottleId && i.Auction.Status == AuctionStatus.Active && !i.Auction.IsDeleted,
            cancellationToken);
}
