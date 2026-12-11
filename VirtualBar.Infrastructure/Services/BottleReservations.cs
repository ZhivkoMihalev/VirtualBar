using Microsoft.EntityFrameworkCore;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// Reserves bottles of a collector's entry for a buyer and frees them again (#130), each in one conditional update on the
/// bottle row, so two callers racing for the last free bottles have one winner. Shared by offers and auctions (#215).
/// The caller owns the transaction.
/// </summary>
internal static class BottleReservations
{
    /// <summary>
    /// Reserves <paramref name="quantity"/> free bottles of the entry (<c>Quantity - ReservedQuantity</c>). Reserved
    /// bottles come off sale first: every SET reads the row as it was before the update, so when the listed bottles are
    /// all reserved the entry is unlisted as <c>UnlistFromSaleAsync</c> does.
    /// </summary>
    /// <returns>False when fewer than <paramref name="quantity"/> bottles are free, or the entry is deleted; nothing
    /// changed then.</returns>
    public static async Task<bool> ReserveAsync(
        AppDbContext db, Guid bottleId, int quantity, DateTime now, CancellationToken cancellationToken)
    {
        var reserved = await db.Bottles
            .Where(b => b.Id == bottleId && !b.IsDeleted && b.Quantity - b.ReservedQuantity >= quantity)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(b => b.ReservedQuantity, b => b.ReservedQuantity + quantity)
                .SetProperty(b => b.ForSaleQuantity, b => b.IsForSale && b.ForSaleQuantity > 0
                    ? (b.ForSaleQuantity > quantity ? b.ForSaleQuantity - quantity : 0)
                    : b.ForSaleQuantity)
                .SetProperty(b => b.IsForSale, b => b.IsForSale && b.ForSaleQuantity > quantity)
                .SetProperty(b => b.AskingPrice, b => b.IsForSale && b.ForSaleQuantity > quantity ? b.AskingPrice : null)
                .SetProperty(b => b.Currency, b => b.IsForSale && b.ForSaleQuantity > quantity ? b.Currency : null)
                .SetProperty(b => b.ForSaleAt, b => b.IsForSale && b.ForSaleQuantity > quantity ? b.ForSaleAt : null)
                .SetProperty(b => b.UpdatedAt, now), cancellationToken);

        return reserved == 1;
    }

    /// <summary>
    /// Frees <paramref name="quantity"/> reserved bottles of the entry. They stay with the collector and off sale; listing
    /// them again is the collector's own call.
    /// </summary>
    /// <returns>False when fewer than <paramref name="quantity"/> bottles are reserved; nothing changed then.</returns>
    public static async Task<bool> ReleaseAsync(
        AppDbContext db, Guid bottleId, int quantity, DateTime now, CancellationToken cancellationToken)
    {
        var released = await db.Bottles
            .Where(b => b.Id == bottleId && b.ReservedQuantity >= quantity)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(b => b.ReservedQuantity, b => b.ReservedQuantity - quantity)
                .SetProperty(b => b.UpdatedAt, now), cancellationToken);

        return released == 1;
    }
}
