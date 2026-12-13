using Microsoft.EntityFrameworkCore;
using VirtualBar.Domain.Enums;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// Which wishes a bottle fulfils: each criterion of the wish (category, distillery, catalog product) is empty or equal
/// to the bottle's. Shared by a listing (<c>WishListMatch</c>) and an auction start (<c>AuctionWishListMatch</c>, #215),
/// so the rule exists once.
/// </summary>
internal static class WishListMatching
{
    /// <summary>The collectors, other than <paramref name="ownerId"/>, with a live wish this bottle fulfils.</summary>
    public static Task<List<Guid>> CollectorsWishingForAsync(
        AppDbContext db,
        Guid ownerId,
        SpiritCategory category,
        Guid? distilleryId,
        Guid? productId,
        CancellationToken cancellationToken) =>
        db.WishListItems
            .Where(w => !w.IsDeleted
                && w.UserId != ownerId
                && (w.Category == null || w.Category == category)
                && (w.DistilleryId == null || w.DistilleryId == distilleryId)
                && (w.ProductId == null || w.ProductId == productId))
            .Select(w => w.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);
}
