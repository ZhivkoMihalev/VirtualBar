using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Products;
using VirtualBar.Application.Interfaces;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Services;
using VirtualBar.Infrastructure.Storage;

namespace VirtualBar.Infrastructure.Decorators;

/// <summary>
/// The guards of an admin's catalog corrections (#126): the caller is an admin (<c>403</c>), the product is live
/// (<c>404</c>), and every field is within the bounds a product request has. An edit is trimmed here, so the service
/// stores it as it gets it.
/// </summary>
public sealed class ProductAdminValidationDecorator(
    IProductAdminService inner,
    AppDbContext db,
    ICurrentUser currentUser) : IProductAdminService
{
    private const string AdminOnly = "Only administrators can edit catalog products.";

    private const string NotFound = "Product not found.";

    public async Task<Result<ProductEditDto>> GetForEditAsync(Guid productId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<ProductEditDto>.Forbidden(AdminOnly);

        if (!await ExistsAsync(productId, cancellationToken))
            return Result<ProductEditDto>.NotFound(NotFound);

        return await inner.GetForEditAsync(productId, cancellationToken);
    }

    public async Task<Result<ProductEditDto>> UpdateAsync(Guid productId, UpdateProductRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<ProductEditDto>.Forbidden(AdminOnly);

        if (!await ExistsAsync(productId, cancellationToken))
            return Result<ProductEditDto>.NotFound(NotFound);

        var edit = Trimmed(request);

        if (Problem(edit) is string problem)
            return Result<ProductEditDto>.Fail(problem);

        string? distilleryName = null;

        if (edit.DistilleryId is Guid distilleryId)
        {
            distilleryName = await db.Distilleries
                .Where(d => d.Id == distilleryId && !d.IsDeleted)
                .Select(d => d.Name)
                .FirstOrDefaultAsync(cancellationToken);

            if (distilleryName is null)
                return Result<ProductEditDto>.Fail("Distillery not found.");
        }

        // A friendly fast path: the filtered unique index on CanonicalKey is the real guard, and the service answers
        // the same Conflict when it loses a race.
        var canonicalKey = ProductKey.For(distilleryName ?? edit.Brand, edit.Name!, edit.Category, edit.Age, null, edit.VolumeMl);

        var taken = await db.Products.AnyAsync(
            p => p.CanonicalKey == canonicalKey && p.Id != productId && !p.IsDeleted, cancellationToken);

        if (taken)
            return Result<ProductEditDto>.Conflict(ProductAdminService.DuplicateMessage, ProductErrorReasons.DuplicateProduct);

        return await inner.UpdateAsync(productId, edit, cancellationToken);
    }

    public async Task<Result<ProductEditDto>> SetImageAsync(Guid productId, IFormFile file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<ProductEditDto>.Forbidden(AdminOnly);

        if (file is null || file.Length == 0)
            return Result<ProductEditDto>.Fail("No file provided.");

        if (file.Length > ProductEditLimits.MaxImageBytes)
            return Result<ProductEditDto>.Fail("File must be under 10 MB.");

        if (!ImageUploadTypes.IsAllowed(file.ContentType))
            return Result<ProductEditDto>.Fail($"Only {ImageUploadTypes.AllowedFormatsLabel} images are allowed.");

        if (!await ExistsAsync(productId, cancellationToken))
            return Result<ProductEditDto>.NotFound(NotFound);

        return await inner.SetImageAsync(productId, file, cancellationToken);
    }

    public async Task<Result<ProductEditDto>> RemoveImageAsync(Guid productId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<ProductEditDto>.Forbidden(AdminOnly);

        if (!await ExistsAsync(productId, cancellationToken))
            return Result<ProductEditDto>.NotFound(NotFound);

        return await inner.RemoveImageAsync(productId, cancellationToken);
    }

    public async Task<Result<ProductMergeDto>> MergeAsync(Guid productId, MergeProductRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<ProductMergeDto>.Forbidden(AdminOnly);

        if (!await ExistsAsync(productId, cancellationToken))
            return Result<ProductMergeDto>.NotFound(NotFound);

        if (request.TargetProductId == productId)
            return Result<ProductMergeDto>.Fail("A product cannot be merged into itself.");

        if (!await ExistsAsync(request.TargetProductId, cancellationToken))
            return Result<ProductMergeDto>.Fail("The product to keep was not found.");

        return await inner.MergeAsync(productId, request, cancellationToken);
    }

    /// <summary>Why the trimmed edit cannot be saved, or null when it can. The distillery and the key are checked apart.</summary>
    private static string? Problem(UpdateProductRequest edit)
    {
        if (edit.Name is null)
            return "Name is required.";

        if (edit.Name.Length > ProductEditLimits.MaxNameLength)
            return $"Name must be {ProductEditLimits.MaxNameLength} characters or fewer.";

        if (edit.Brand is { Length: > ProductEditLimits.MaxBrandLength })
            return $"Brand must be {ProductEditLimits.MaxBrandLength} characters or fewer.";

        if (!Enum.IsDefined(edit.Category))
            return "Category is invalid.";

        if (edit.Country is { Length: > ProductEditLimits.MaxPlaceLength } || edit.Region is { Length: > ProductEditLimits.MaxPlaceLength })
            return $"Country and region must be {ProductEditLimits.MaxPlaceLength} characters or fewer.";

        if (edit.Age is < ProductEditLimits.MinAge or > ProductEditLimits.MaxAge)
            return $"Age must be between {ProductEditLimits.MinAge} and {ProductEditLimits.MaxAge} years.";

        if (edit.AbvPercent is < ProductEditLimits.MinAbvPercent or > ProductEditLimits.MaxAbvPercent)
            return $"ABV must be between {ProductEditLimits.MinAbvPercent} and {ProductEditLimits.MaxAbvPercent} percent.";

        if (edit.VolumeMl is < ProductEditLimits.MinVolumeMl or > ProductEditLimits.MaxVolumeMl)
            return $"Volume must be between {ProductEditLimits.MinVolumeMl} and {ProductEditLimits.MaxVolumeMl} millilitres.";

        if (edit.Barcode is not null && !BarcodeFormat.IsValid(edit.Barcode))
            return "Invalid barcode.";

        if (edit.Description is { Length: > ProductEditLimits.MaxDescriptionLength })
            return $"Description must be {ProductEditLimits.MaxDescriptionLength} characters or fewer.";

        return ProductYears.Problem(edit.Name, edit.VintageYear, edit.ReleaseYear);
    }

    /// <summary>The edit with every text trimmed and every blank text null, as the product will store it.</summary>
    private static UpdateProductRequest Trimmed(UpdateProductRequest request) => new()
    {
        Name = Trim(request.Name),
        Brand = Trim(request.Brand),
        DistilleryId = request.DistilleryId,
        Category = request.Category,
        Country = Trim(request.Country),
        Region = Trim(request.Region),
        Age = request.Age,
        VintageYear = request.VintageYear,
        ReleaseYear = request.ReleaseYear,
        AbvPercent = request.AbvPercent,
        VolumeMl = request.VolumeMl,
        Barcode = Trim(request.Barcode),
        Description = Trim(request.Description)
    };

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private Task<bool> ExistsAsync(Guid productId, CancellationToken cancellationToken) =>
        db.Products.AnyAsync(p => p.Id == productId && !p.IsDeleted, cancellationToken);
}
