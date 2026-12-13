namespace VirtualBar.Application.Common;

/// <summary>
/// The arithmetic of a bid (#215): the increment, the next minimum, and the bound that lets the database decide a bid
/// against the auction's current price without <c>CEILING</c>, which EF Core cannot translate on SQLite.
/// </summary>
public static class AuctionPricing
{
    /// <summary>The increment of an auction without one of its own: a percentage of the price rounded up, at least 1.</summary>
    public static decimal AutomaticIncrement(decimal price, int percent) =>
        Math.Max(1m, Math.Ceiling(price * percent / 100m));

    /// <summary>The increment of the next bid: the seller's own, or the automatic one of the current (or starting) price.</summary>
    public static decimal Increment(decimal startingPrice, decimal? currentPrice, decimal? minIncrement, int percent) =>
        minIncrement ?? AutomaticIncrement(currentPrice ?? startingPrice, percent);

    /// <summary>The lowest bid accepted now: the starting price before the first bid, then the current price plus the increment.</summary>
    public static decimal NextMinimumBid(decimal startingPrice, decimal? currentPrice, decimal? minIncrement, int percent) =>
        currentPrice is decimal current
            ? current + (minIncrement ?? AutomaticIncrement(current, percent))
            : startingPrice;

    /// <summary>
    /// The highest current price, in whole cents, whose automatic minimum <paramref name="amount"/> reaches; 0 when it
    /// reaches none. A price plus its automatic increment never falls as the price rises, so <paramref name="amount"/>
    /// clears a current price exactly when that price is at most this bound: the bid's conditional update compares the
    /// row's price with it, and so decides against the price the row holds when the update runs.
    /// </summary>
    public static decimal HighestPriceClearedAutomatically(decimal amount, int percent)
    {
        var low = 0L;
        var high = (long)Math.Floor(amount * 100m);

        while (low < high)
        {
            var middle = low + (high - low + 1) / 2;
            var price = middle / 100m;

            if (price + AutomaticIncrement(price, percent) <= amount)
                low = middle;
            else
                high = middle - 1;
        }

        return low / 100m;
    }

    /// <summary>Whether an amount is in whole cents, as the database stores it (<c>decimal(18,2)</c>).</summary>
    public static bool IsWholeCents(decimal amount) => decimal.Round(amount, 2) == amount;
}
