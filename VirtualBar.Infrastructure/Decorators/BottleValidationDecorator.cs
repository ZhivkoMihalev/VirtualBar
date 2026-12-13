using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Bottles;
using VirtualBar.Application.Interfaces;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Infrastructure.Decorators;

public sealed class BottleValidationDecorator(
    BottleService inner,
    AppDbContext db,
    ICurrentUser currentUser) : IBottleService
{
    private const string InvalidBarcode = "Barcode must be 8 to 14 digits.";

    /// <summary>The refusal of a listing without a photo (#237).</summary>
    public const string PhotoRequiredMessage = "Add a photo of the bottle before you list it for sale.";

    public async Task<Result<List<BottleDto>>> GetBottlesByUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (userId == Guid.Empty)
            return Result<List<BottleDto>>.Fail("User ID is required.");

        return await inner.GetBottlesByUserAsync(userId, cancellationToken);
    }

    public async Task<Result<BottleDto>> GetBottleByIdAsync(Guid bottleId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return await inner.GetBottleByIdAsync(bottleId, cancellationToken);
    }

    public async Task<Result<BottleDto>> AddBottleAsync(AddBottleRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(request.Name))
            return Result<BottleDto>.Fail("Name is required.");

        if (request.Quantity is < 1 or > BottleLimits.MaxQuantity)
            return Result<BottleDto>.Fail($"Quantity must be between 1 and {BottleLimits.MaxQuantity}.");

        if (!string.IsNullOrWhiteSpace(request.Barcode) && !BarcodeFormat.IsValid(request.Barcode))
            return Result<BottleDto>.Fail(InvalidBarcode);

        if (request.DistilleryId is Guid distilleryId)
        {
            var distilleryExists = await db.Distilleries
                .AnyAsync(d => d.Id == distilleryId && !d.IsDeleted, cancellationToken);
            if (!distilleryExists)
                return Result<BottleDto>.NotFound("Distillery not found.");
        }

        if (request.ProductId is Guid productId)
        {
            var productExists = await db.Products
                .AnyAsync(p => p.Id == productId && !p.IsDeleted, cancellationToken);
            if (!productExists)
                return Result<BottleDto>.Fail("Selected product does not exist.");
        }

        return await inner.AddBottleAsync(request, cancellationToken);
    }

    public async Task<Result<BottleDto>> UpdateBottleAsync(Guid bottleId, UpdateBottleRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(request.Name))
            return Result<BottleDto>.Fail("Name is required.");

        if (request.Quantity is < 1 or > BottleLimits.MaxQuantity)
            return Result<BottleDto>.Fail($"Quantity must be between 1 and {BottleLimits.MaxQuantity}.");

        if (!string.IsNullOrWhiteSpace(request.Barcode) && !BarcodeFormat.IsValid(request.Barcode))
            return Result<BottleDto>.Fail(InvalidBarcode);

        var bottle = await db.Bottles.FirstOrDefaultAsync(b => b.Id == bottleId && !b.IsDeleted, cancellationToken);
        if (bottle is null)
            return Result<BottleDto>.NotFound("Bottle not found.");

        if (bottle.UserId != currentUser.UserId)
            return Result<BottleDto>.Forbidden("Forbidden.");

        // Shrinking the stack below the listed count would leave the marketplace offering bottles the
        // owner no longer has. Unlisting (or re-listing fewer) is the owner's explicit call, not ours.
        if (request.Quantity < bottle.ForSaleQuantity)
            return Result<BottleDto>.Conflict($"Quantity cannot drop below the {bottle.ForSaleQuantity} bottles listed for sale.");

        // A bottle reserved for a buyer leaves the entry when they confirm receipt (#130), so it must still be there.
        if (request.Quantity < bottle.ForSaleQuantity + bottle.ReservedQuantity)
            return Result<BottleDto>.Conflict(
                $"Quantity cannot drop below the {bottle.ForSaleQuantity + bottle.ReservedQuantity} bottles listed for sale or reserved for buyers.");

        if (request.DistilleryId is Guid distilleryId)
        {
            var distilleryExists = await db.Distilleries
                .AnyAsync(d => d.Id == distilleryId && !d.IsDeleted, cancellationToken);
            if (!distilleryExists)
                return Result<BottleDto>.NotFound("Distillery not found.");
        }

        // A null ProductId simply unlinks the bottle from the catalog — only a set value is validated.
        if (request.ProductId is Guid productId)
        {
            var productExists = await db.Products
                .AnyAsync(p => p.Id == productId && !p.IsDeleted, cancellationToken);
            if (!productExists)
                return Result<BottleDto>.Fail("Selected product does not exist.");
        }

        return await inner.UpdateBottleAsync(bottleId, request, cancellationToken);
    }

    public async Task<Result<bool>> RemoveBottleAsync(Guid bottleId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var bottle = await db.Bottles.FirstOrDefaultAsync(b => b.Id == bottleId && !b.IsDeleted, cancellationToken);
        if (bottle is null)
            return Result<bool>.NotFound("Bottle not found.");

        if (bottle.UserId != currentUser.UserId)
            return Result<bool>.Forbidden("Forbidden.");

        // The buyer's confirmation takes the reserved bottle out of this entry (#130); the deal ends first.
        if (bottle.ReservedQuantity > 0)
            return Result<bool>.Conflict("This bottle is reserved for a buyer. Cancel the deal before removing it.");

        return await inner.RemoveBottleAsync(bottleId, cancellationToken);
    }

    public async Task<Result<bool>> ReorderBottlesAsync(ReorderBottlesRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (request.BottleIds is not { Count: > 0 })
            return Result<bool>.Fail("Bottle IDs are required.");

        if (request.BottleIds.Distinct().Count() != request.BottleIds.Count)
            return Result<bool>.Fail("Bottle IDs must be unique.");

        var ownedIds = await db.Bottles
            .Where(b => b.UserId == currentUser.UserId && !b.IsDeleted)
            .Select(b => b.Id)
            .ToListAsync(cancellationToken);

        if (request.BottleIds.Except(ownedIds).Any())
            return Result<bool>.NotFound("Bottle not found.");

        return await inner.ReorderBottlesAsync(request, cancellationToken);
    }

    public async Task<Result<bool>> ListForSaleAsync(Guid bottleId, ListForSaleRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var bottle = await db.Bottles.FirstOrDefaultAsync(b => b.Id == bottleId && !b.IsDeleted, cancellationToken);
        if (bottle is null)
            return Result<bool>.NotFound("Bottle not found.");

        if (bottle.UserId != currentUser.UserId)
            return Result<bool>.Forbidden("Forbidden.");

        // Already-for-sale guard: re-listing would re-stamp ForSaleAt and re-fire the BottleListedForSale
        // + WishListMatch fan-out, spamming followers/wish-list owners. Unlist first to re-list.
        if (bottle.IsForSale)
            return Result<bool>.Conflict("Bottle is already listed for sale.");

        // A stack can go on sale in part, so the offered count is bounded by what the owner holds and has not
        // reserved for a buyer (#130).
        var freeQuantity = bottle.Quantity - bottle.ReservedQuantity;
        if (freeQuantity < 1)
            return Result<bool>.Conflict("Every bottle of this entry is reserved for a buyer.");

        // A sale shows the bottle (#237): a bottle without a photo cannot go on the marketplace.
        if (!await db.BottleImages.AnyAsync(i => i.BottleId == bottleId && !i.IsDeleted, cancellationToken))
            return Result<bool>.Conflict(PhotoRequiredMessage, BottleErrorReasons.PhotoRequired);

        if (request.Quantity < 1 || request.Quantity > freeQuantity)
            return Result<bool>.Fail($"For sale quantity must be between 1 and {freeQuantity}.");

        if (!SupportedCurrencies.IsSupported(request.Currency))
            return Result<bool>.Fail(SupportedCurrencies.NotSupportedMessage);

        return await inner.ListForSaleAsync(bottleId, request, cancellationToken);
    }

    public async Task<Result<bool>> UnlistFromSaleAsync(Guid bottleId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var bottle = await db.Bottles.FirstOrDefaultAsync(b => b.Id == bottleId && !b.IsDeleted, cancellationToken);
        if (bottle is null)
            return Result<bool>.NotFound("Bottle not found.");

        if (bottle.UserId != currentUser.UserId)
            return Result<bool>.Forbidden("Forbidden.");

        if (!bottle.IsForSale)
            return Result<bool>.Fail("Bottle is not listed for sale.");

        return await inner.UnlistFromSaleAsync(bottleId, cancellationToken);
    }

    public async Task<Result<List<BottleDto>>> GetMarketplaceAsync(MarketplaceQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sanitized = new MarketplaceQuery
        {
            Search   = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(),
            Category = query.Category,
            Sort     = query.Sort is "price_asc" or "price_desc" or "newest" ? query.Sort : null,
        };

        return await inner.GetMarketplaceAsync(sanitized, cancellationToken);
    }
}
