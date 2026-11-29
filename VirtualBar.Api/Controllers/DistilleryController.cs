using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VirtualBar.Api.Extensions;
using VirtualBar.Application.DTOs.Distillery;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Enums;

namespace VirtualBar.Api.Controllers;

[ApiController]
[Route("api/distilleries")]
[Authorize]
public sealed class DistilleryController(IDistilleryService distilleryService) : ControllerBase
{
    /// <summary>Returns all distilleries ordered by name, optionally filtered by spirit category.</summary>
    /// <param name="category">Optional spirit category filter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">List of distilleries.</response>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> GetAll([FromQuery] SpiritCategory? category, CancellationToken cancellationToken)
    {
        var result = await distilleryService.GetAllAsync(category, cancellationToken);
        return result.Success
            ? Ok(result.Data)
            : result.ToActionResult(this);
    }

    /// <summary>The distillery page: the distillery with its profile and photos, its products count, and the score, top flavors, owners and listings count of all its bottles.</summary>
    /// <param name="id">The distillery id.</param>
    /// <param name="lang">The language of the description, falling back to Bulgarian (default "bg").</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The distillery with its aggregates.</response>
    /// <response code="404">Distillery not found or deleted.</response>
    [HttpGet("{id:guid}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetById(Guid id, [FromQuery] string lang = "bg", CancellationToken cancellationToken = default)
    {
        var result = await distilleryService.GetDistilleryAsync(id, lang, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>The distillery's profile with every translation, for the admin's form (admin only).</summary>
    /// <param name="id">The distillery id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The founding year, the website and the descriptions.</response>
    /// <response code="403">Not an administrator.</response>
    /// <response code="404">Distillery not found or deleted.</response>
    [HttpGet("{id:guid}/profile")]
    public async Task<IActionResult> GetProfile(Guid id, CancellationToken cancellationToken)
    {
        var result = await distilleryService.GetProfileAsync(id, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Replaces the distillery's founding year, website and descriptions (admin only).</summary>
    /// <param name="id">The distillery id.</param>
    /// <param name="request">The whole profile; a language left out is removed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The saved profile.</response>
    /// <response code="400">An unknown or repeated language, a missing Bulgarian description, a description over 10,000 characters, a year out of range, or a website that is not https://.</response>
    /// <response code="403">Not an administrator.</response>
    /// <response code="404">Distillery not found or deleted.</response>
    [HttpPut("{id:guid}/profile")]
    public async Task<IActionResult> UpdateProfile(Guid id, [FromBody] UpdateDistilleryProfileRequest request, CancellationToken cancellationToken)
    {
        var result = await distilleryService.UpdateProfileAsync(id, request, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Uploads a photo of the distillery, added last in its gallery (admin only).</summary>
    /// <param name="id">The distillery id.</param>
    /// <param name="file">A JPEG, PNG or WebP image, at most 10 MB.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The photo, with its URL under /uploads/distilleries/.</response>
    /// <response code="400">No file, another type, over 10 MB, or the distillery has 20 photos already.</response>
    /// <response code="403">Not an administrator.</response>
    /// <response code="404">Distillery not found or deleted.</response>
    [HttpPost("{id:guid}/photos")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> AddPhoto(Guid id, IFormFile file, CancellationToken cancellationToken)
    {
        var result = await distilleryService.AddPhotoAsync(id, file, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }

    /// <summary>Deletes a photo of the distillery and its file (admin only).</summary>
    /// <param name="id">The distillery id.</param>
    /// <param name="photoId">The photo id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="204">Deleted.</response>
    /// <response code="403">Not an administrator.</response>
    /// <response code="404">No live photo of this distillery has the id.</response>
    [HttpDelete("{id:guid}/photos/{photoId:guid}")]
    public async Task<IActionResult> DeletePhoto(Guid id, Guid photoId, CancellationToken cancellationToken)
    {
        var result = await distilleryService.DeletePhotoAsync(id, photoId, cancellationToken);
        return result.Success ? NoContent() : result.ToActionResult(this);
    }

    /// <summary>Puts the distillery's photos in a new order; the first becomes the header (admin only).</summary>
    /// <param name="id">The distillery id.</param>
    /// <param name="request">Every live photo id of the distillery, each once, in the new order.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">The photos in their new order.</response>
    /// <response code="400">The ids are not exactly the distillery's live photos.</response>
    /// <response code="403">Not an administrator.</response>
    /// <response code="404">Distillery not found or deleted.</response>
    [HttpPut("{id:guid}/photos/order")]
    public async Task<IActionResult> ReorderPhotos(Guid id, [FromBody] ReorderDistilleryPhotosRequest request, CancellationToken cancellationToken)
    {
        var result = await distilleryService.ReorderPhotosAsync(id, request, cancellationToken);
        return result.Success ? Ok(result.Data) : result.ToActionResult(this);
    }
}
