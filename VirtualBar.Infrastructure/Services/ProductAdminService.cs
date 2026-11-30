using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Products;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Entities;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Storage;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// An admin's corrections to the catalog (#126). <see cref="Decorators.ProductAdminValidationDecorator"/> checks the
/// caller, the products and every field first, so nothing here guards a precondition.
/// </summary>
public sealed class ProductAdminService(
    AppDbContext db,
    ICurrentUser currentUser,
    IWebHostEnvironment env) : IProductAdminService
{
    /// <summary>The folder under <c>wwwroot/uploads</c> that holds the product images (#126).</summary>
    internal const string ImageFolder = "products";

    /// <summary>The answer when another live product already has the key an edit would give.</summary>
    internal const string DuplicateMessage = "A product with these fields already exists. Merge the two instead.";

    public async Task<Result<ProductEditDto>> GetForEditAsync(Guid productId, CancellationToken cancellationToken)
    {
        var product = await LoadAsync(productId, cancellationToken);

        return Result<ProductEditDto>.Ok(Map(product, LiveDistilleryName(product)));
    }

    public async Task<Result<ProductEditDto>> UpdateAsync(Guid productId, UpdateProductRequest request, CancellationToken cancellationToken)
    {
        // Without its distillery: the edit may change DistilleryId, and a loaded navigation would contradict it.
        var product = await db.Products.FirstAsync(p => p.Id == productId, cancellationToken);

        var distilleryName = request.DistilleryId is Guid distilleryId
            ? await db.Distilleries.Where(d => d.Id == distilleryId).Select(d => d.Name).FirstAsync(cancellationToken)
            : null;

        // The decorator has trimmed the request, so the name is the one the product gets.
        var name = request.Name!;
        var canonicalKey = ProductKey.For(distilleryName ?? request.Brand, name, request.Category, request.Age, null, request.VolumeMl);

        // The old key is retired, so the seeder never inserts the original seed row again as a duplicate of the
        // product just corrected.
        if (canonicalKey != product.CanonicalKey)
        {
            var oldKey = product.CanonicalKey;
            var alreadyRetired = await db.ProductRetiredKeys
                .AnyAsync(k => k.ProductId == product.Id && k.CanonicalKey == oldKey, cancellationToken);

            if (!alreadyRetired)
                db.ProductRetiredKeys.Add(new ProductRetiredKey { ProductId = product.Id, CanonicalKey = oldKey });
        }

        var now = DateTime.UtcNow;

        product.Name = name;
        product.Brand = request.Brand;
        product.DistilleryId = request.DistilleryId;
        product.Category = request.Category;
        product.Country = request.Country;
        product.Region = request.Region;
        product.Age = request.Age;
        product.VintageYear = request.VintageYear;
        product.ReleaseYear = request.ReleaseYear;
        product.AbvPercent = request.AbvPercent;
        product.VolumeMl = request.VolumeMl;
        product.Barcode = request.Barcode;
        product.Description = request.Description;
        product.CanonicalKey = canonicalKey;
        product.EditedAt = now;
        product.UpdatedAt = now;

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another live product took the same key between the decorator's check and this save: the unique index is
            // the real guard. Nothing of this edit stays tracked.
            db.ChangeTracker.Clear();
            return Result<ProductEditDto>.Conflict(DuplicateMessage, ProductErrorReasons.DuplicateProduct);
        }

        return Result<ProductEditDto>.Ok(Map(product, distilleryName));
    }

    public async Task<Result<ProductEditDto>> SetImageAsync(Guid productId, IFormFile file, CancellationToken cancellationToken)
    {
        // The extension comes from the content type the decorator checked, never from the client's file name, so no
        // markup or executable extension can be stored under wwwroot.
        ImageUploadTypes.TryGetExtension(file.ContentType, out var extension);
        var fileName = $"{Guid.NewGuid()}{extension}";

        var directory = UploadFolder.DirectoryOf(env, ImageFolder);
        Directory.CreateDirectory(directory);

        await using (var stream = File.Create(Path.Combine(directory, fileName)))
        {
            await file.CopyToAsync(stream, cancellationToken);
        }

        var product = await LoadAsync(productId, cancellationToken);

        // The previous file stays: a bottle that linked the image shows the very same file.
        product.ImageUrl = $"{UploadFolder.UrlPrefixOf(ImageFolder)}{fileName}";
        product.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(cancellationToken);

        return Result<ProductEditDto>.Ok(Map(product, LiveDistilleryName(product)));
    }

    public async Task<Result<ProductEditDto>> RemoveImageAsync(Guid productId, CancellationToken cancellationToken)
    {
        var product = await LoadAsync(productId, cancellationToken);

        // Only the product lets go of the image; the file stays for the bottles that linked it.
        product.ImageUrl = null;
        product.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(cancellationToken);

        return Result<ProductEditDto>.Ok(Map(product, LiveDistilleryName(product)));
    }

    public async Task<Result<ProductMergeDto>> MergeAsync(Guid productId, MergeProductRequest request, CancellationToken cancellationToken)
    {
        var duplicate = await db.Products.FirstAsync(p => p.Id == productId, cancellationToken);
        var target = await db.Products.FirstAsync(p => p.Id == request.TargetProductId, cancellationToken);
        var now = DateTime.UtcNow;

        // A dry run makes exactly the same changes, in memory only, and throws them away: so its counts are the merge's.
        var result = new ProductMergeDto
        {
            ProductId = duplicate.Id,
            TargetProductId = target.Id,
            DryRun = request.DryRun,
            BottlesMoved = await MoveBottlesAsync(duplicate, target, now, cancellationToken),
            BarcodesMoved = await MoveBarcodesAsync(duplicate, target, now, cancellationToken),
            RequestsMoved = await MoveRequestsAsync(duplicate, target, now, cancellationToken)
        };

        (result.WishesMoved, result.WishesRemoved) = await MoveWishesAsync(duplicate, target, now, cancellationToken);

        // Soft-deleted, so its page answers 404 and the seeder still finds its key and never inserts it again.
        duplicate.IsDeleted = true;
        duplicate.DeletedAt = now;
        duplicate.UpdatedAt = now;

        if (request.DryRun)
            db.ChangeTracker.Clear();
        else
            await db.SaveChangesAsync(cancellationToken);

        return Result<ProductMergeDto>.Ok(result);
    }

    /// <summary>
    /// Links the duplicate's live bottles to the product that stays. Their own fields stay as they are: a bottle's
    /// fields are its display truth. Its price key becomes the target's, and its reviews follow it.
    /// </summary>
    private async Task<int> MoveBottlesAsync(Product duplicate, Product target, DateTime now, CancellationToken cancellationToken)
    {
        var bottles = await db.Bottles
            .Where(b => b.ProductId == duplicate.Id && !b.IsDeleted)
            .ToListAsync(cancellationToken);

        foreach (var bottle in bottles)
        {
            bottle.ProductId = target.Id;
            bottle.UpdatedAt = now;
        }

        return bottles.Count;
    }

    /// <summary>
    /// Gives the product that stays the duplicate's barcodes it does not know yet in any form. A barcode it already
    /// has, or one an admin removed from it (a decision that the barcode is not that product), is not moved: the
    /// duplicate's pair is removed instead. The duplicate's own barcode becomes the target's own when it has none, else
    /// a pair recorded by the admin. Returns how many barcodes the target gained.
    /// </summary>
    private async Task<int> MoveBarcodesAsync(Product duplicate, Product target, DateTime now, CancellationToken cancellationToken)
    {
        var known = (await db.ProductBarcodes
            .Where(b => b.ProductId == target.Id)
            .Select(b => b.Barcode)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        if (target.Barcode is not null)
            known.Add(target.Barcode);

        bool IsKnown(string barcode) => BarcodeFormat.Equivalents(barcode).Any(known.Contains);

        var pairs = await db.ProductBarcodes
            .Where(b => b.ProductId == duplicate.Id && !b.IsDeleted)
            .OrderBy(b => b.CreatedAt)
            .ToListAsync(cancellationToken);

        var moved = 0;

        foreach (var pair in pairs)
        {
            pair.UpdatedAt = now;

            if (IsKnown(pair.Barcode))
            {
                pair.IsDeleted = true;
                pair.DeletedAt = now;
                continue;
            }

            pair.ProductId = target.Id;
            known.Add(pair.Barcode);
            moved++;
        }

        if (duplicate.Barcode is not string ownBarcode || IsKnown(ownBarcode))
            return moved;

        if (target.Barcode is null)
        {
            target.Barcode = ownBarcode;
            target.UpdatedAt = now;
        }
        else
        {
            db.ProductBarcodes.Add(new ProductBarcode
            {
                ProductId = target.Id,
                Barcode = ownBarcode,
                AddedByUserId = currentUser.UserId
            });
        }

        return moved + 1;
    }

    /// <summary>The approved requests that created or chose the duplicate now point to the product that stays.</summary>
    private async Task<int> MoveRequestsAsync(Product duplicate, Product target, DateTime now, CancellationToken cancellationToken)
    {
        var requests = await db.ProductRequests
            .Where(r => r.ResolvedProductId == duplicate.Id)
            .ToListAsync(cancellationToken);

        foreach (var request in requests)
        {
            request.ResolvedProductId = target.Id;
            request.UpdatedAt = now;
        }

        return requests.Count;
    }

    /// <summary>
    /// Moves the live wishes for the duplicate to the product that stays. A collector who already wishes for it keeps
    /// one wish: the duplicate's is removed, or the same wish would stand twice on their list and in the marketplace.
    /// </summary>
    private async Task<(int Moved, int Removed)> MoveWishesAsync(Product duplicate, Product target, DateTime now, CancellationToken cancellationToken)
    {
        var wishers = (await db.WishListItems
            .Where(w => w.ProductId == target.Id && !w.IsDeleted)
            .Select(w => w.UserId)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var wishes = await db.WishListItems
            .Where(w => w.ProductId == duplicate.Id && !w.IsDeleted)
            .OrderBy(w => w.CreatedAt)
            .ToListAsync(cancellationToken);

        var moved = 0;

        foreach (var wish in wishes)
        {
            wish.UpdatedAt = now;

            if (!wishers.Add(wish.UserId))
            {
                wish.IsDeleted = true;
                wish.DeletedAt = now;
                continue;
            }

            wish.ProductId = target.Id;
            moved++;
        }

        return (moved, wishes.Count - moved);
    }

    private Task<Product> LoadAsync(Guid productId, CancellationToken cancellationToken) =>
        db.Products
            .Include(p => p.Distillery)
            .FirstAsync(p => p.Id == productId, cancellationToken);

    private static string? LiveDistilleryName(Product product) =>
        product.Distillery is { IsDeleted: false } distillery ? distillery.Name : null;

    private static ProductEditDto Map(Product product, string? distilleryName) => new()
    {
        Id = product.Id,
        Name = product.Name,
        Brand = product.Brand,
        DistilleryId = product.DistilleryId,
        DistilleryName = distilleryName,
        Category = product.Category,
        Country = product.Country,
        Region = product.Region,
        Age = product.Age,
        VintageYear = product.VintageYear,
        ReleaseYear = product.ReleaseYear,
        AbvPercent = product.AbvPercent,
        VolumeMl = product.VolumeMl,
        Barcode = product.Barcode,
        ImageUrl = product.ImageUrl,
        Description = product.Description,
        Origin = product.Origin,
        EditedAt = product.EditedAt
    };
}
