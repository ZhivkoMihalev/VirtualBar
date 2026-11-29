using Microsoft.AspNetCore.Http;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Distillery;
using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.Interfaces;

public interface IDistilleryService
{
    Task<Result<List<DistilleryDto>>> GetAllAsync(SpiritCategory? category, CancellationToken cancellationToken);

    /// <summary>
    /// The distillery page (#129): the distillery, its catalog products count, and the community score, top flavors,
    /// owners and listings count over every non-deleted bottle of it; with its admin-written profile in
    /// <paramref name="lang"/>, falling back to Bulgarian, and its photos (#142). <c>NotFound</c> for an unknown or
    /// deleted distillery.
    /// </summary>
    Task<Result<DistilleryDetailDto>> GetDistilleryAsync(Guid distilleryId, string lang, CancellationToken cancellationToken);

    /// <summary>The profile with every translation, for the admin's form (#142). Admin only.</summary>
    Task<Result<DistilleryProfileDto>> GetProfileAsync(Guid distilleryId, CancellationToken cancellationToken);

    /// <summary>Replaces the founding year, the website and the translations (#142). Admin only.</summary>
    Task<Result<DistilleryProfileDto>> UpdateProfileAsync(Guid distilleryId, UpdateDistilleryProfileRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Saves a JPEG, PNG or WebP under <c>/uploads/distilleries/</c> and adds it last in the gallery; a distillery's
    /// first photo becomes its primary (#142). Admin only.
    /// </summary>
    Task<Result<DistilleryPhotoDto>> AddPhotoAsync(Guid distilleryId, IFormFile file, CancellationToken cancellationToken);

    /// <summary>
    /// Soft-deletes the photo and removes its file; deleting the primary makes the next photo the primary (#142).
    /// Admin only.
    /// </summary>
    Task<Result<bool>> DeletePhotoAsync(Guid distilleryId, Guid photoId, CancellationToken cancellationToken);

    /// <summary>Puts the live photos in the order given; the first becomes the primary (#142). Admin only.</summary>
    Task<Result<List<DistilleryPhotoDto>>> ReorderPhotosAsync(Guid distilleryId, ReorderDistilleryPhotosRequest request, CancellationToken cancellationToken);
}
