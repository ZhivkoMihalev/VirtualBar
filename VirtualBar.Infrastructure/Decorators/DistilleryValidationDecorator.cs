using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Distillery;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Storage;

namespace VirtualBar.Infrastructure.Decorators;

public sealed class DistilleryValidationDecorator(
    IDistilleryService inner,
    AppDbContext db,
    ICurrentUser currentUser,
    ILogger<DistilleryValidationDecorator> logger) : IDistilleryService
{
    private const string AdminOnly = "Only administrators can edit distillery profiles.";

    private const string NotFound = "Distillery not found.";

    public async Task<Result<List<DistilleryDto>>> GetAllAsync(SpiritCategory? category, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return await inner.GetAllAsync(category, cancellationToken);
    }

    public async Task<Result<DistilleryDetailDto>> GetDistilleryAsync(Guid distilleryId, string lang, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!await ExistsAsync(distilleryId, cancellationToken))
            return Result<DistilleryDetailDto>.NotFound(NotFound);

        if (string.IsNullOrWhiteSpace(lang))
            lang = DistilleryProfileLimits.RequiredLanguage;

        return await inner.GetDistilleryAsync(distilleryId, lang.Trim(), cancellationToken);
    }

    public async Task<Result<DistilleryProfileDto>> GetProfileAsync(Guid distilleryId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<DistilleryProfileDto>.Forbidden(AdminOnly);

        if (!await ExistsAsync(distilleryId, cancellationToken))
            return Result<DistilleryProfileDto>.NotFound(NotFound);

        return await inner.GetProfileAsync(distilleryId, cancellationToken);
    }

    public async Task<Result<DistilleryProfileDto>> UpdateProfileAsync(Guid distilleryId, UpdateDistilleryProfileRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<DistilleryProfileDto>.Forbidden(AdminOnly);

        if (!await ExistsAsync(distilleryId, cancellationToken))
            return Result<DistilleryProfileDto>.NotFound(NotFound);

        // A JSON null binds to a null list.
        var translations = request.Translations ?? [];

        if (translations.Any(t => !DistilleryProfileLimits.Languages.Contains(t.LanguageCode)))
            return Result<DistilleryProfileDto>.Fail("Only Bulgarian (bg) and English (en) descriptions are supported.");

        if (translations.GroupBy(t => t.LanguageCode).Any(g => g.Count() > 1))
            return Result<DistilleryProfileDto>.Fail("Each language can be given only once.");

        // A blank description is no description: it is dropped rather than stored.
        var kept = translations
            .Select(t => new DistilleryTranslationDto { LanguageCode = t.LanguageCode, About = (t.About ?? string.Empty).Trim() })
            .Where(t => t.About.Length > 0)
            .ToList();

        if (kept.Any(t => t.About.Length > DistilleryProfileLimits.MaxAboutLength))
            return Result<DistilleryProfileDto>.Fail(
                $"A description can be at most {DistilleryProfileLimits.MaxAboutLength} characters.");

        if (kept.Count > 0 && kept.All(t => t.LanguageCode != DistilleryProfileLimits.RequiredLanguage))
            return Result<DistilleryProfileDto>.Fail("The Bulgarian description is required.");

        if (request.FoundedYear is int year && (year < DistilleryProfileLimits.MinFoundedYear || year > DateTime.UtcNow.Year))
            return Result<DistilleryProfileDto>.Fail(
                $"The founding year must be between {DistilleryProfileLimits.MinFoundedYear} and this year.");

        var website = string.IsNullOrWhiteSpace(request.WebsiteUrl) ? null : request.WebsiteUrl.Trim();
        if (website is not null && !DistilleryProfileLimits.IsValidWebsiteUrl(website))
            return Result<DistilleryProfileDto>.Fail("The website must be an https:// address.");

        return await inner.UpdateProfileAsync(
            distilleryId,
            new UpdateDistilleryProfileRequest { FoundedYear = request.FoundedYear, WebsiteUrl = website, Translations = kept },
            cancellationToken);
    }

    public async Task<Result<DistilleryPhotoDto>> AddPhotoAsync(Guid distilleryId, IFormFile file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<DistilleryPhotoDto>.Forbidden(AdminOnly);

        if (file is null || file.Length == 0)
            return Result<DistilleryPhotoDto>.Fail("No file provided.");

        if (file.Length > DistilleryProfileLimits.MaxPhotoBytes)
            return Result<DistilleryPhotoDto>.Fail("File must be under 10 MB.");

        if (!ImageUploadTypes.IsAllowed(file.ContentType))
            return Result<DistilleryPhotoDto>.Fail($"Only {ImageUploadTypes.AllowedFormatsLabel} images are allowed.");

        if (!await ExistsAsync(distilleryId, cancellationToken))
            return Result<DistilleryPhotoDto>.NotFound(NotFound);

        var photos = await db.DistilleryPhotos.CountAsync(p => p.DistilleryId == distilleryId && !p.IsDeleted, cancellationToken);
        if (photos >= DistilleryProfileLimits.MaxPhotos)
            return Result<DistilleryPhotoDto>.Fail($"A distillery can have at most {DistilleryProfileLimits.MaxPhotos} photos.");

        return await inner.AddPhotoAsync(distilleryId, file, cancellationToken);
    }

    public async Task<Result<bool>> DeletePhotoAsync(Guid distilleryId, Guid photoId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<bool>.Forbidden(AdminOnly);

        // A photo of another distillery is not this distillery's, whoever asks.
        var isLivePhoto = await db.DistilleryPhotos.AnyAsync(
            p => p.Id == photoId && p.DistilleryId == distilleryId && !p.IsDeleted && !p.Distillery.IsDeleted,
            cancellationToken);
        if (!isLivePhoto)
            return Result<bool>.NotFound("Photo not found.");

        try
        {
            return await inner.DeletePhotoAsync(distilleryId, photoId, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The photo is deleted (its row is saved first); only its file stayed behind, so the answer is a success.
            logger.LogWarning(exception, "Distillery photo {PhotoId} was deleted, but its file could not be removed.", photoId);
            return Result<bool>.Ok(true);
        }
    }

    public async Task<Result<List<DistilleryPhotoDto>>> ReorderPhotosAsync(Guid distilleryId, ReorderDistilleryPhotosRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<List<DistilleryPhotoDto>>.Forbidden(AdminOnly);

        if (!await ExistsAsync(distilleryId, cancellationToken))
            return Result<List<DistilleryPhotoDto>>.NotFound(NotFound);

        var ids = request.PhotoIds ?? [];
        var live = await db.DistilleryPhotos
            .Where(p => p.DistilleryId == distilleryId && !p.IsDeleted)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);

        // Exactly the live photos, each once: anything else would leave a photo without a place in the gallery.
        if (ids.Count != live.Count || ids.Distinct().Count() != ids.Count || !ids.All(live.Contains))
            return Result<List<DistilleryPhotoDto>>.Fail("Send every photo of the distillery exactly once.");

        return await inner.ReorderPhotosAsync(distilleryId, new ReorderDistilleryPhotosRequest { PhotoIds = ids }, cancellationToken);
    }

    private Task<bool> ExistsAsync(Guid distilleryId, CancellationToken cancellationToken) =>
        db.Distilleries.AnyAsync(d => d.Id == distilleryId && !d.IsDeleted, cancellationToken);
}
