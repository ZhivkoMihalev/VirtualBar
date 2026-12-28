using Microsoft.EntityFrameworkCore;
using VirtualBar.Domain.Entities;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// The name a notification to other collectors gives a bottle (#179): a follower's "added a bottle" and "listed for
/// sale" (<see cref="BottleService"/>, and <see cref="OfferService"/> for a bought bottle) and a wish match. An untitled
/// auction takes it as its title, which every notification about it carries (#259, <see cref="AuctionService"/>). The
/// catalog's names often leave the brand out ("16 Year Old"), so a bottle linked to a live product is named with its
/// brand, as the wish card names a product: "Lagavulin · 16 Year Old".
/// </summary>
internal static class BottleNotificationName
{
    /// <summary>
    /// The bottle's own name with its product's brand in front. The brand falls back to the live distillery, as in
    /// <see cref="ProductMapping"/>. A name that already starts with it ("Roku Gin"), an unlinked bottle, a deleted
    /// product, or a product with neither keeps the bottle's own name.
    /// </summary>
    public static Task<string> OfAsync(AppDbContext db, Bottle bottle, CancellationToken cancellationToken) =>
        OfAsync(db, bottle.Name, bottle.ProductId, cancellationToken);

    /// <summary>The same, for a bottle of which only the name and the product are read.</summary>
    public static async Task<string> OfAsync(
        AppDbContext db, string bottleName, Guid? productId, CancellationToken cancellationToken)
    {
        if (productId is not Guid linkedProductId)
            return bottleName;

        var brand = await db.Products
            .Where(p => p.Id == linkedProductId && !p.IsDeleted)
            .Select(p => p.Brand ?? (p.Distillery != null && !p.Distillery.IsDeleted ? p.Distillery.Name : null))
            .FirstOrDefaultAsync(cancellationToken);

        return brand is null || bottleName.StartsWith(brand, StringComparison.OrdinalIgnoreCase)
            ? bottleName
            : $"{brand} · {bottleName}";
    }
}
