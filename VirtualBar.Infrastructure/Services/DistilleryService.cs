using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.Common;
using VirtualBar.Application.DTOs.Distillery;
using VirtualBar.Application.Interfaces;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Services;

public sealed class DistilleryService(AppDbContext db) : IDistilleryService
{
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

    public async Task<Result<DistilleryDetailDto>> GetDistilleryAsync(Guid distilleryId, CancellationToken cancellationToken)
    {
        // The decorator has already checked that the distillery exists and is not deleted.
        var distillery = await db.Distilleries
            .AsNoTracking()
            .Include(d => d.Categories)
            .FirstAsync(d => d.Id == distilleryId, cancellationToken);

        var detail = new DistilleryDetailDto
        {
            Id = distillery.Id,
            Name = distillery.Name,
            Country = distillery.Country,
            Region = distillery.Region,
            Categories = distillery.Categories.Select(c => c.Category).Order().ToList()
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

    private static DistilleryDto Map(Distillery d) => new()
    {
        Id = d.Id,
        Name = d.Name,
        Country = d.Country,
        Region = d.Region,
        Categories = d.Categories.Select(c => c.Category).ToList()
    };
}
