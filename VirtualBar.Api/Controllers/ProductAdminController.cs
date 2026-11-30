using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VirtualBar.Api.Extensions;
using VirtualBar.Application.DTOs.Products;
using VirtualBar.Application.Interfaces;

namespace VirtualBar.Api.Controllers;

/// <summary>An admin's corrections to the catalog (#126): editing a product, its image, and merging duplicates.</summary>
[ApiController]
[Route("api/products")]
[Authorize]
public sealed class ProductAdminController(IProductAdminService productAdminService) : ControllerBase
{
    /// <summary>The product's own fields as stored, for the edit form (admin only).</summary>
    /// <param name="id">The product id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The product's fields; the brand without the distillery fallback.</response>
    /// <response code="403">Not an administrator.</response>
    /// <response code="404">Product not found or deleted.</response>
    [HttpGet("{id:guid}/edit")]
    public async Task<IActionResult> GetForEdit(Guid id, CancellationToken cancellationToken)
    {
        var result = await productAdminService.GetForEditAsync(id, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Replaces the product's editable fields and recomputes its canonical key (admin only).</summary>
    /// <param name="id">The product id.</param>
    /// <param name="request">Every editable field; an empty one is cleared.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The saved product.</response>
    /// <response code="400">A field out of bounds, a year the name does not show, or an unknown distillery.</response>
    /// <response code="403">Not an administrator.</response>
    /// <response code="404">Product not found or deleted.</response>
    /// <response code="409">Another live product has these fields (reason DuplicateProduct): merge the two instead.</response>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateProductRequest request, CancellationToken cancellationToken)
    {
        var result = await productAdminService.UpdateAsync(id, request, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Uploads the product's image, which replaces the one it had (admin only).</summary>
    /// <param name="id">The product id.</param>
    /// <param name="file">A JPEG, PNG or WebP image, at most 10 MB.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The product, with its image under /uploads/products/.</response>
    /// <response code="400">No file, another type, or over 10 MB.</response>
    /// <response code="403">Not an administrator.</response>
    /// <response code="404">Product not found or deleted.</response>
    [HttpPost("{id:guid}/image")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> SetImage(Guid id, IFormFile file, CancellationToken cancellationToken)
    {
        var result = await productAdminService.SetImageAsync(id, file, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Takes the image off the product; bottles that linked it keep showing it (admin only).</summary>
    /// <param name="id">The product id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The product, without an image.</response>
    /// <response code="403">Not an administrator.</response>
    /// <response code="404">Product not found or deleted.</response>
    [HttpDelete("{id:guid}/image")]
    public async Task<IActionResult> RemoveImage(Guid id, CancellationToken cancellationToken)
    {
        var result = await productAdminService.RemoveImageAsync(id, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Merges the product (a duplicate) into the one that stays; a dry run, the default, only counts (admin only).</summary>
    /// <param name="id">The duplicate's id.</param>
    /// <param name="request">The product that stays, and whether this is a dry run.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">What would move on a dry run, what moved otherwise.</response>
    /// <response code="400">The product to keep is the same product, or is unknown or deleted.</response>
    /// <response code="403">Not an administrator.</response>
    /// <response code="404">Product not found or deleted.</response>
    [HttpPost("{id:guid}/merge")]
    public async Task<IActionResult> Merge(Guid id, [FromBody] MergeProductRequest request, CancellationToken cancellationToken)
    {
        var result = await productAdminService.MergeAsync(id, request, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }
}
