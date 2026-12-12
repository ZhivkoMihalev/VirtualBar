using System.Linq.Expressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VirtualBar.Application.Common;
using VirtualBar.Domain.Entities;
using VirtualBar.Infrastructure.Persistence;

namespace VirtualBar.Infrastructure.Services;

/// <summary>
/// Moves reserved bottles of a seller's entry to a buyer's bar when a deal completes (#130), and puts them into that bar
/// when the buyer adds them (#218, #220). Shared by offers and auctions (#215), so the list of copied fields and the
/// rule of which entry a bought bottle joins each exist once.
/// </summary>
internal static class BottleTransfer
{
    private const string BottleUploadsPath = "/uploads/bottles/";

    /// <summary>
    /// Takes <paramref name="quantity"/> reserved bottles out of the seller's entry, which goes with its last bottle, and
    /// adds the buyer's copy to the context, with its barcode recorded for the product. The caller saves, inside its
    /// transaction, and then gives the copy its image with <see cref="CopyPrimaryImageAsync"/>.
    /// </summary>
    /// <param name="markOrigin">Sets on the copy the deal it came from (e.g. <c>AcquiredFromOfferId</c>).</param>
    /// <returns>The sold entry as it was, with its images, and the buyer's new bottle; null when fewer than
    /// <paramref name="quantity"/> bottles are reserved in the seller's bar, nothing changed then.</returns>
    public static async Task<(Bottle Sold, Bottle Bought)?> MoveReservedAsync(
        AppDbContext db,
        Guid bottleId,
        int quantity,
        Guid buyerId,
        Action<Bottle> markOrigin,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var sold = await db.Bottles
            .AsNoTracking()
            .Include(b => b.Images.Where(i => !i.IsDeleted).OrderBy(i => i.SortOrder))
            .Include(b => b.Product)
            .Include(b => b.Distillery)
            .FirstAsync(b => b.Id == bottleId, cancellationToken);

        var taken = await db.Bottles
            .Where(b => b.Id == bottleId && !b.IsDeleted && b.ReservedQuantity >= quantity)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(b => b.Quantity, b => b.Quantity - quantity)
                .SetProperty(b => b.ReservedQuantity, b => b.ReservedQuantity - quantity)
                .SetProperty(b => b.IsDeleted, b => b.Quantity <= quantity)
                .SetProperty(b => b.DeletedAt, b => b.Quantity <= quantity ? now : b.DeletedAt)
                .SetProperty(b => b.UpdatedAt, now), cancellationToken);

        if (taken == 0)
            return null;

        var bought = CopyForBuyer(sold, buyerId, quantity);
        markOrigin(bought);
        db.Bottles.Add(bought);

        if (bought.Barcode is string barcode && bought.ProductId is Guid productId)
            await ProductBarcodeRecorder.RecordAsync(db, productId, barcode, buyerId, cancellationToken);

        return (sold, bought);
    }

    /// <summary>
    /// Puts a bought bottle, hidden in the buyer's bar since the deal completed (#218), into that bar (#220). A live entry
    /// of the buyer's with the same catalog product, vintage and condition takes the copy's bottles, the oldest such entry
    /// that stays within <see cref="BottleLimits.MaxQuantity"/>; the copy then stays hidden, as the record of the
    /// purchase. A copy without a product, or with no such entry, is restored instead, as the buyer's newest bottle. The
    /// caller runs it inside its transaction.
    /// </summary>
    /// <param name="isCopy">Which bottle is the copy (e.g. by <c>AcquiredFromOfferId</c>); only a hidden one counts.</param>
    /// <returns>The id of the entry that holds the bottles now: the one they joined, or the copy itself; null when there is
    /// no hidden copy, nothing changed then.</returns>
    public static async Task<Guid?> AddToBuyersBarAsync(
        AppDbContext db,
        Expression<Func<Bottle, bool>> isCopy,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var copy = await db.Bottles
            .AsNoTracking()
            .Where(isCopy)
            .Where(b => b.IsDeleted)
            .Select(b => new { b.Id, b.UserId, b.ProductId, b.VintageYear, b.Condition, b.Quantity })
            .FirstOrDefaultAsync(cancellationToken);

        if (copy is null)
            return null;

        if (copy.ProductId is Guid productId)
        {
            var mostBeforeJoining = BottleLimits.MaxQuantity - copy.Quantity;

            var entryId = await db.Bottles
                .Where(b => b.UserId == copy.UserId && !b.IsDeleted && b.ProductId == productId
                    && b.VintageYear == copy.VintageYear && b.Condition == copy.Condition
                    && b.Quantity <= mostBeforeJoining)
                .OrderBy(b => b.CreatedAt)
                .ThenBy(b => b.Id)
                .Select(b => (Guid?)b.Id)
                .FirstOrDefaultAsync(cancellationToken);

            // The entry may have been removed or filled since it was read; the copy is restored then.
            if (entryId is Guid id)
            {
                var joined = await db.Bottles
                    .Where(b => b.Id == id && !b.IsDeleted && b.Quantity <= mostBeforeJoining)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(b => b.Quantity, b => b.Quantity + copy.Quantity)
                        .SetProperty(b => b.UpdatedAt, now), cancellationToken);

                if (joined == 1)
                    return id;
            }
        }

        // The bottle enters the bar now, so it counts as added now: CreatedAt puts it with the newest bottles.
        await db.Bottles
            .Where(b => b.Id == copy.Id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(b => b.IsDeleted, false)
                .SetProperty(b => b.DeletedAt, (DateTime?)null)
                .SetProperty(b => b.CreatedAt, now)
                .SetProperty(b => b.UpdatedAt, now), cancellationToken);

        return copy.Id;
    }

    /// <summary>
    /// Gives the buyer's bottle the sold bottle's cover image. An uploaded file is copied, so the seller deleting their
    /// own image later cannot take the buyer's with it; any other URL is kept as it is. Only a file inside the bottle
    /// uploads folder is ever copied, whatever the stored URL says. A failure is logged: the deal is already complete.
    /// </summary>
    public static async Task CopyPrimaryImageAsync(
        AppDbContext db,
        IWebHostEnvironment env,
        ILogger logger,
        Bottle sold,
        Guid boughtId,
        CancellationToken cancellationToken)
    {
        var image = sold.Images.FirstOrDefault(i => i.IsPrimary) ?? sold.Images.FirstOrDefault();
        if (image is null)
            return;

        try
        {
            var url = image.Url;

            if (url.StartsWith(BottleUploadsPath, StringComparison.Ordinal))
            {
                var uploadsDir = Path.GetFullPath(Path.Combine(
                    env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), "uploads", "bottles"));
                var source = Path.GetFullPath(Path.Combine(uploadsDir, url[BottleUploadsPath.Length..]));

                if (!source.StartsWith(uploadsDir + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(source))
                    return;

                var fileName = $"{Guid.NewGuid()}{Path.GetExtension(source)}";
                File.Copy(source, Path.Combine(uploadsDir, fileName));
                url = BottleUploadsPath + fileName;
            }

            db.BottleImages.Add(new BottleImage { BottleId = boughtId, Url = url, IsPrimary = true, SortOrder = 0 });
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Could not give bottle {BoughtId} the image of bottle {SoldId}.", boughtId, sold.Id);
        }
    }

    /// <summary>
    /// The buyer's bottle: the sold one's identity, not for sale. A deleted product or distillery is left out rather than
    /// copied, and the seller's own description stays with the seller.
    /// </summary>
    private static Bottle CopyForBuyer(Bottle sold, Guid buyerId, int quantity) => new()
    {
        UserId = buyerId,
        Name = sold.Name,
        DistilleryId = sold.Distillery is { IsDeleted: false } ? sold.DistilleryId : null,
        ProductId = sold.Product is { IsDeleted: false } ? sold.ProductId : null,
        Region = sold.Region,
        Country = sold.Country,
        Category = sold.Category,
        Age = sold.Age,
        VintageYear = sold.VintageYear,
        AbvPercent = sold.AbvPercent,
        VolumeMl = sold.VolumeMl,
        Barcode = sold.Barcode,
        Condition = sold.Condition,
        IsLimited = sold.IsLimited,
        Quantity = quantity,
    };
}
