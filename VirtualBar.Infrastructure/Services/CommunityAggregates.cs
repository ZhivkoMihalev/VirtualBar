using Microsoft.EntityFrameworkCore;
using VirtualBar.Application.DTOs.Products;
using VirtualBar.Domain.Entities;
using VirtualBar.Domain.Enums;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// The community numbers a public page computes on read over a set of bottles: the product page over the bottles
/// linked to a product (<see cref="ProductCatalogService"/>), the distillery page over the bottles of a distillery
/// (<see cref="DistilleryService"/>, #129). One place, so both pages rank owners and flavors the same way.
/// </summary>
internal static class CommunityAggregates
{
    public const int TopFlavorsCount = 3;

    public const int MaxOwners = 20;

    /// <summary>
    /// The most chosen flavors of the given review flavors, ties in enum order: the same ranking and tie-break as a
    /// single bottle's top flavors in <see cref="BottleReviewService"/>.
    /// </summary>
    public static Task<List<FlavorTag>> TopFlavorsAsync(IQueryable<BottleReviewFlavor> flavors, CancellationToken cancellationToken) =>
        flavors
            .GroupBy(f => f.Flavor)
            .Select(g => new { Flavor = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Flavor)
            .Take(TopFlavorsCount)
            .Select(x => x.Flavor)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// The top <see cref="MaxOwners"/> owners of the given bottles. Every total counts physical bottles, so one ×3 entry
    /// outweighs two single ones; ties go by display name, then id.
    /// </summary>
    public static Task<List<ProductOwnerDto>> TopOwnersAsync(IQueryable<Bottle> bottles, CancellationToken cancellationToken) =>
        bottles
            .GroupBy(b => new { b.UserId, b.User.DisplayName, b.User.AvatarUrl })
            .Select(g => new ProductOwnerDto
            {
                UserId = g.Key.UserId,
                DisplayName = g.Key.DisplayName,
                AvatarUrl = g.Key.AvatarUrl,
                BottleCount = g.Sum(b => b.Quantity)
            })
            .OrderByDescending(o => o.BottleCount)
            .ThenBy(o => o.DisplayName)
            .ThenBy(o => o.UserId)
            .Take(MaxOwners)
            .ToListAsync(cancellationToken);

    /// <summary>An average score to 1 decimal. Rounded in memory: Math.Round over a nullable aggregate does not translate reliably.</summary>
    public static double? RoundScore(double? average) => average is { } value ? Math.Round(value, 1) : null;
}
