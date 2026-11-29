using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.News;
using VirtualBar.Application.Interfaces;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Storage;
using VirtualBar.Infrastructure.Services;

namespace VirtualBar.Infrastructure.Decorators;

public sealed class NewsValidationDecorator(
    NewsService inner,
    AppDbContext db,
    ICurrentUser currentUser) : INewsService
{
    public async Task<Result<List<NewsPostDto>>> GetAllAsync(int skip, int take, string lang, Guid? distilleryId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (skip < 0) skip = 0;
        if (take < 1 || take > 100) take = 20;
        if (string.IsNullOrWhiteSpace(lang)) lang = "bg";

        // A distillery's news: an unknown distillery is a missing page, not an empty list (#142).
        if (distilleryId is Guid id
            && !await db.Distilleries.AnyAsync(d => d.Id == id && !d.IsDeleted, cancellationToken))
            return Result<List<NewsPostDto>>.NotFound("Distillery not found.");

        return await inner.GetAllAsync(skip, take, lang, distilleryId, cancellationToken);
    }

    public async Task<Result<NewsPostDto>> GetByIdAsync(Guid id, string lang, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (id == Guid.Empty)
            return Result<NewsPostDto>.NotFound("News post not found.");

        if (string.IsNullOrWhiteSpace(lang)) lang = "bg";

        var exists = await db.NewsPosts.AnyAsync(p => p.Id == id && !p.IsDeleted, cancellationToken);
        if (!exists)
            return Result<NewsPostDto>.NotFound("News post not found.");

        return await inner.GetByIdAsync(id, lang, cancellationToken);
    }

    public async Task<Result<NewsPostDto>> CreateAsync(CreateNewsPostRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<NewsPostDto>.Forbidden("Only administrators can create news posts.");

        if (request.Translations.Count == 0)
            return Result<NewsPostDto>.Fail("At least one translation is required.");

        if (!request.Translations.Any(t => t.LanguageCode == "bg"))
            return Result<NewsPostDto>.Fail("Bulgarian translation is required.");

        foreach (var tr in request.Translations)
        {
            if (string.IsNullOrWhiteSpace(tr.LanguageCode))
                return Result<NewsPostDto>.Fail("Language code is required.");

            if (string.IsNullOrWhiteSpace(tr.Title))
                return Result<NewsPostDto>.Fail("Title is required.");

            if (string.IsNullOrWhiteSpace(tr.Content))
                return Result<NewsPostDto>.Fail("Content is required.");
        }

        var distilleries = await DistilleryTagsAsync(request.DistilleryIds, cancellationToken);
        if (distilleries.Problem is not null)
            return Result<NewsPostDto>.Fail(distilleries.Problem);
        request.DistilleryIds = distilleries.Ids;

        return await inner.CreateAsync(request, cancellationToken);
    }

    public async Task<Result<NewsPostDto>> UpdateAsync(Guid id, UpdateNewsPostRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<NewsPostDto>.Forbidden("Only administrators can update news posts.");

        if (id == Guid.Empty)
            return Result<NewsPostDto>.NotFound("News post not found.");

        var exists = await db.NewsPosts.AnyAsync(p => p.Id == id && !p.IsDeleted, cancellationToken);
        if (!exists)
            return Result<NewsPostDto>.NotFound("News post not found.");

        if (request.Translations.Count == 0)
            return Result<NewsPostDto>.Fail("At least one translation is required.");

        foreach (var tr in request.Translations)
        {
            if (string.IsNullOrWhiteSpace(tr.LanguageCode))
                return Result<NewsPostDto>.Fail("Language code is required.");

            if (string.IsNullOrWhiteSpace(tr.Title))
                return Result<NewsPostDto>.Fail("Title is required.");

            if (string.IsNullOrWhiteSpace(tr.Content))
                return Result<NewsPostDto>.Fail("Content is required.");
        }

        var distilleries = await DistilleryTagsAsync(request.DistilleryIds, cancellationToken);
        if (distilleries.Problem is not null)
            return Result<NewsPostDto>.Fail(distilleries.Problem);
        request.DistilleryIds = distilleries.Ids;

        return await inner.UpdateAsync(id, request, cancellationToken);
    }

    /// <summary>
    /// The distilleries a post names (#142), repeats dropped; a problem when there are more than
    /// <see cref="DistilleryProfileLimits.MaxNewsDistilleries"/> or one is unknown or deleted.
    /// </summary>
    private async Task<(List<Guid> Ids, string? Problem)> DistilleryTagsAsync(List<Guid>? requested, CancellationToken cancellationToken)
    {
        // A JSON null binds to a null list: no tags.
        var ids = (requested ?? []).Distinct().ToList();

        if (ids.Count > DistilleryProfileLimits.MaxNewsDistilleries)
            return (ids, $"A post can name at most {DistilleryProfileLimits.MaxNewsDistilleries} distilleries.");

        var known = await db.Distilleries.CountAsync(d => ids.Contains(d.Id) && !d.IsDeleted, cancellationToken);
        return known == ids.Count ? (ids, null) : (ids, "Distillery not found.");
    }

    public async Task<Result<bool>> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<bool>.Forbidden("Only administrators can delete news posts.");

        if (id == Guid.Empty)
            return Result<bool>.Fail("Post ID is required.");

        var exists = await db.NewsPosts.AnyAsync(p => p.Id == id && !p.IsDeleted, cancellationToken);
        if (!exists)
            return Result<bool>.NotFound("News post not found.");

        return await inner.DeleteAsync(id, cancellationToken);
    }

    public async Task<Result<string>> UploadCoverAsync(IFormFile file, string saveDirectory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!currentUser.IsAdmin)
            return Result<string>.Forbidden("Only administrators can upload news covers.");

        if (file is null || file.Length == 0)
            return Result<string>.Fail("No file provided.");

        if (file.Length > 10 * 1024 * 1024)
            return Result<string>.Fail("File must be under 10 MB.");

        if (!ImageUploadTypes.IsAllowed(file.ContentType))
            return Result<string>.Fail($"Only {ImageUploadTypes.AllowedFormatsLabel} images are allowed.");

        return await inner.UploadCoverAsync(file, saveDirectory, cancellationToken);
    }
}
