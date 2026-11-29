using Microsoft.AspNetCore.Http;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Products;

namespace VirtualBar.Application.Interfaces;

/// <summary>An admin's corrections to the catalog (#126): editing a product, its image, and merging duplicates. Admin only.</summary>
public interface IProductAdminService
{
    /// <summary>The product's own fields as stored, for the edit form. <c>NotFound</c> for an unknown or deleted product.</summary>
    Task<Result<ProductEditDto>> GetForEditAsync(Guid productId, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the product's editable fields and recomputes its canonical key. A changed key is retired, so the seeder
    /// never inserts the original row again. <c>Conflict</c> with <see cref="ProductErrorReasons.DuplicateProduct"/>
    /// when another live product already has the new key.
    /// </summary>
    Task<Result<ProductEditDto>> UpdateAsync(Guid productId, UpdateProductRequest request, CancellationToken cancellationToken);

    /// <summary>Uploads the product's image under <c>/uploads/products/</c> and makes it the product's image.</summary>
    Task<Result<ProductEditDto>> SetImageAsync(Guid productId, IFormFile file, CancellationToken cancellationToken);

    /// <summary>Takes the image off the product. The file stays: bottles that linked the image still show it.</summary>
    Task<Result<ProductEditDto>> RemoveImageAsync(Guid productId, CancellationToken cancellationToken);

    /// <summary>
    /// Merges the product (the duplicate) into <see cref="MergeProductRequest.TargetProductId"/>: its live bottles,
    /// barcodes, wishes and approved requests move, and it is soft-deleted. A dry run only counts what would move.
    /// </summary>
    Task<Result<ProductMergeDto>> MergeAsync(Guid productId, MergeProductRequest request, CancellationToken cancellationToken);
}
