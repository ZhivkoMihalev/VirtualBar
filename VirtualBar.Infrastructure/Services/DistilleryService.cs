using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Distillery;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Storage;

namespace VirtualBar.Infrastructure.Services;

public sealed class DistilleryService(AppDbContext db, IWebHostEnvironment env) : IDistilleryService
{
    /// <summary>The folder under <c>wwwroot/uploads</c> that holds the distillery photos (#142).</summary>
    internal const string PhotoFolder = "distilleries";

    public async Task<Result<List<DistilleryDto>>> GetAllAsync(SpiritCategory? category, CancellationToken cancellationToken)
    {
        var q = db.Distilleries
            .Where(d => !d.IsDeleted)
            .Include(d => d.Categories)
            .AsQueryable();

        if (category.HasValue)
            q = q.Where(d => d.Categories.Any(c => c.Category == category.Value));

        var distilleries = await q
            .OrderBy(d => d.Name)
            .ToListAsync(cancellationToken);

        return Result<List<DistilleryDto>>.Ok(distilleries.Select(Map).ToList());
    }

    public async Task<Result<DistilleryDetailDto>> GetDistilleryAsync(Guid distilleryId, string lang, CancellationToken cancellationToken)
    {
        // The decorator has already checked that the distillery exists and is not deleted.
        var distillery = await db.Distilleries
            .AsNoTracking()
            .Include(d => d.Categories)
            .Include(d => d.Translations)
            .FirstAsync(d => d.Id == distilleryId, cancellationToken);

        var detail = new DistilleryDetailDto
        {
            Id = distillery.Id,
            Name = distillery.Name,
            Country = distillery.Country,
            Region = distillery.Region,
            Categories = distillery.Categories.Select(c => c.Category).Order().ToList(),
            // The asked language, else Bulgarian, as the news falls back (#142).
            About = (distillery.Translations.FirstOrDefault(t => t.LanguageCode == lang)
                ?? distillery.Translations.FirstOrDefault(t => t.LanguageCode == DistilleryProfileLimits.RequiredLanguage))?.About,
            FoundedYear = distillery.FoundedYear,
            WebsiteUrl = distillery.WebsiteUrl,
            Photos = await LivePhotos(distilleryId).Select(p => MapPhoto(p)).ToListAsync(cancellationToken)
        };

        detail.ProductsCount = await db.Products
            .CountAsync(p => p.DistilleryId == distilleryId && !p.IsDeleted, cancellationToken);

        // Every bottle of the distillery counts, linked to a catalog product or typed by hand: the bottle's own
        // distillery is its display truth (#129).
        var bottles = db.Bottles
            .AsNoTracking()
            .Where(b => b.DistilleryId == distilleryId && !b.IsDeleted);

        var reviews = db.BottleReviews
            .AsNoTracking()
            .Where(r => !r.IsDeleted && !r.Bottle.IsDeleted && r.Bottle.DistilleryId == distilleryId);

        detail.ReviewsCount = await reviews.CountAsync(cancellationToken);
        detail.AverageScore = CommunityAggregates.RoundScore(
            await reviews.AverageAsync(r => (double?)r.Score, cancellationToken));

        detail.TopFlavors = await CommunityAggregates.TopFlavorsAsync(
            db.BottleReviewFlavors
                .Where(f => !f.Review.IsDeleted && !f.Review.Bottle.IsDeleted && f.Review.Bottle.DistilleryId == distilleryId),
            cancellationToken);

        detail.OwnersCount = await bottles.Select(b => b.UserId).Distinct().CountAsync(cancellationToken);
        detail.Owners = await CommunityAggregates.TopOwnersAsync(bottles, cancellationToken);

        // Only the count, for everyone: the page leads to the listings through its products' pages.
        detail.ListingsCount = await bottles.CountAsync(b => b.IsForSale, cancellationToken);

        return Result<DistilleryDetailDto>.Ok(detail);
    }

    public async Task<Result<DistilleryProfileDto>> GetProfileAsync(Guid distilleryId, CancellationToken cancellationToken)
    {
        var distillery = await db.Distilleries
            .AsNoTracking()
            .Include(d => d.Translations)
            .FirstAsync(d => d.Id == distilleryId, cancellationToken);

        return Result<DistilleryProfileDto>.Ok(MapProfile(distillery));
    }

    public async Task<Result<DistilleryProfileDto>> UpdateProfileAsync(Guid distilleryId, UpdateDistilleryProfileRequest request, CancellationToken cancellationToken)
    {
        // The decorator has checked every field, trimmed the text and dropped the blank translations.
        var distillery = await db.Distilleries
            .Include(d => d.Translations)
            .FirstAsync(d => d.Id == distilleryId, cancellationToken);

        distillery.FoundedYear = request.FoundedYear;
        distillery.WebsiteUrl = request.WebsiteUrl;
        distillery.UpdatedAt = DateTime.UtcNow;

        // The request is the whole profile: a language it leaves out is removed.
        var removed = distillery.Translations
            .Where(t => request.Translations.All(r => r.LanguageCode != t.LanguageCode))
            .ToList();
        db.DistilleryTranslations.RemoveRange(removed);

        foreach (var translation in request.Translations)
        {
            var existing = distillery.Translations.FirstOrDefault(t => t.LanguageCode == translation.LanguageCode);
            if (existing is not null)
                existing.About = translation.About;
            else
                distillery.Translations.Add(new DistilleryTranslation
                {
                    DistilleryId = distillery.Id,
                    LanguageCode = translation.LanguageCode,
                    About = translation.About
                });
        }

        await db.SaveChangesAsync(cancellationToken);

        return Result<DistilleryProfileDto>.Ok(MapProfile(distillery));
    }

    public async Task<Result<DistilleryPhotoDto>> AddPhotoAsync(Guid distilleryId, IFormFile file, CancellationToken cancellationToken)
    {
        // The extension comes from the content type the decorator checked, never from the client's file name, so no
        // markup or executable extension can be stored under wwwroot.
        ImageUploadTypes.TryGetExtension(file.ContentType, out var extension);
        var fileName = $"{Guid.NewGuid()}{extension}";

        var directory = UploadFolder.DirectoryOf(env, PhotoFolder);
        Directory.CreateDirectory(directory);

        await using (var stream = File.Create(Path.Combine(directory, fileName)))
        {
            await file.CopyToAsync(stream, cancellationToken);
        }

        var live = db.DistilleryPhotos.Where(p => p.DistilleryId == distilleryId && !p.IsDeleted);
        var isFirst = !await live.AnyAsync(cancellationToken);

        var photo = new DistilleryPhoto
        {
            DistilleryId = distilleryId,
            Url = $"{UploadFolder.UrlPrefixOf(PhotoFolder)}{fileName}",
            IsPrimary = isFirst,
            // Last in the gallery, after the highest order still live, so a deleted photo leaves no tie behind.
            SortOrder = isFirst ? 0 : await live.MaxAsync(p => p.SortOrder, cancellationToken) + 1
        };

        db.DistilleryPhotos.Add(photo);
        await db.SaveChangesAsync(cancellationToken);

        return Result<DistilleryPhotoDto>.Ok(MapPhoto(photo));
    }

    public async Task<Result<bool>> DeletePhotoAsync(Guid distilleryId, Guid photoId, CancellationToken cancellationToken)
    {
        // The decorator has checked that the photo is a live photo of this distillery.
        var photo = await db.DistilleryPhotos.FirstAsync(p => p.Id == photoId, cancellationToken);

        photo.IsDeleted = true;
        photo.DeletedAt = DateTime.UtcNow;

        if (photo.IsPrimary)
        {
            photo.IsPrimary = false;

            // The page always has a header while the distillery has photos: the next one in the gallery takes over.
            var next = await LivePhotos(distilleryId, tracked: true)
                .Where(p => p.Id != photoId)
                .FirstOrDefaultAsync(cancellationToken);

            if (next is not null)
                next.IsPrimary = true;
        }

        await db.SaveChangesAsync(cancellationToken);

        // The file belongs to this photo alone: the server made its URL for it. The row is the truth, so it is deleted
        // first; a file that is there but cannot be removed is the decorator's to handle.
        var filePath = UploadFolder.FilePathOf(env, PhotoFolder, photo.Url);
        if (filePath is not null && File.Exists(filePath))
            File.Delete(filePath);

        return Result<bool>.Ok(true);
    }

    public async Task<Result<List<DistilleryPhotoDto>>> ReorderPhotosAsync(Guid distilleryId, ReorderDistilleryPhotosRequest request, CancellationToken cancellationToken)
    {
        // The decorator has checked that the ids are exactly the live photos, each once.
        var photos = await db.DistilleryPhotos
            .Where(p => p.DistilleryId == distilleryId && !p.IsDeleted)
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        for (var i = 0; i < request.PhotoIds.Count; i++)
        {
            var photo = photos[request.PhotoIds[i]];
            photo.SortOrder = i;
            photo.IsPrimary = i == 0;
        }

        await db.SaveChangesAsync(cancellationToken);

        return Result<List<DistilleryPhotoDto>>.Ok(request.PhotoIds.Select(id => MapPhoto(photos[id])).ToList());
    }

    /// <summary>The live photos of a distillery, the primary first, then in gallery order.</summary>
    private IQueryable<DistilleryPhoto> LivePhotos(Guid distilleryId, bool tracked = false)
    {
        var photos = tracked ? db.DistilleryPhotos : db.DistilleryPhotos.AsNoTracking();

        return photos
            .Where(p => p.DistilleryId == distilleryId && !p.IsDeleted)
            .OrderByDescending(p => p.IsPrimary)
            .ThenBy(p => p.SortOrder)
            .ThenBy(p => p.CreatedAt)
            .ThenBy(p => p.Id);
    }

    private static DistilleryDto Map(Distillery d) => new()
    {
        Id = d.Id,
        Name = d.Name,
        Country = d.Country,
        Region = d.Region,
        Categories = d.Categories.Select(c => c.Category).ToList()
    };

    private static DistilleryProfileDto MapProfile(Distillery distillery) => new()
    {
        FoundedYear = distillery.FoundedYear,
        WebsiteUrl = distillery.WebsiteUrl,
        Translations = distillery.Translations
            .OrderBy(t => t.LanguageCode != DistilleryProfileLimits.RequiredLanguage)
            .ThenBy(t => t.LanguageCode)
            .Select(t => new DistilleryTranslationDto { LanguageCode = t.LanguageCode, About = t.About })
            .ToList()
    };

    private static DistilleryPhotoDto MapPhoto(DistilleryPhoto photo) => new()
    {
        Id = photo.Id,
        Url = photo.Url,
        IsPrimary = photo.IsPrimary,
        SortOrder = photo.SortOrder
    };
}
