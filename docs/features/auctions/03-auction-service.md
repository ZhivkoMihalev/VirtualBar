# 03 — Auction service: start, edit, cancel, bid, watch, reads

> Depends on: **02** · Read `00-OVERVIEW.md` first.

## Goal
`AuctionService` + `AuctionValidationDecorator`, with service tests at 100 % branch coverage.

## Start (`StartAsync`)
- **Decorator:** legal notice accepted; currency supported; `StartingPrice` > 0 and ≤ `MaxAmount`; `MinIncrement`
  null or > 0; `ReservePrice` null or ≥ `StartingPrice` and ≤ `MaxAmount`; `DurationDays` in the allowed list; 1 to
  `MaxBottlesPerLot` bottles in all; no bottle twice; each bottle exists, is not deleted (`404`), is the caller's
  (`403`) and has `Quantity` free (`409 NoBottleLeft` as a fast path); the caller has fewer than
  `MaxRunningPerSeller` active auctions (`409 TooManyRunning`); title required for more than one bottle, ≤ 150.
- **Service**, one transaction: for each item, ordered by `BottleId`, `BottleReservations.ReserveAsync` (the
  conditional update `ReservedQuantity + q WHERE Quantity - ReservedQuantity >= q AND IsDeleted = 0`, PR 0); a 0-row
  result rolls back →
  `409 NoBottleLeft`. A listed bottle loses the reserved part of `ForSaleQuantity` and is unlisted with its last
  listed one, as an offer's accept does. Then the auction (`Active`, `StartsAt = now`, `EndsAt = now + days`,
  `TermsAcceptedAt = now`) and its items.
- **After the commit:** `AuctionStarted` to followers, `AuctionWishListMatch` (slice 05).

## Edit (`EditAsync`) and cancel (`CancelAsync`)
- Seller only (`403`), `Active` (`409 AuctionEnded`), no bid (`409 HasBids`); the edit's fields validated as at the
  start.
- Both are conditional updates `WHERE Status = Active AND BidsCount = 0`: a bid in between wins and the edit or cancel
  answers `409 HasBids`.
- Cancel: `Cancelled`, `CancelledAt`, and the bottles freed (`ReservedQuantity - q`) in the same transaction.

## Admin cancel (`AdminCancelAsync`)
`IsAdmin` only (`403`); `Active` only; as cancel but with bids allowed and `CancelledByAdmin = true`;
`AuctionCancelled` to bidders and watchers.

## Bid (`PlaceBidAsync`)
- **Decorator:** the auction exists (`404`); the caller is not the seller (`403`); `Active` and `EndsAt > now`
  (`409 AuctionEnded`); `Amount` ≤ `MaxAmount`; `Amount` ≥ the next minimum (`400 BidTooLow`).
  - Next minimum: the starting price before any bid; afterwards `CurrentPrice + increment`, where the increment is
    `MinIncrement` or `max(1, ceil(CurrentPrice × DefaultIncrementPercent / 100))`.
  - The decorator's check is only a fast path on what it read; the service decides against the row itself.
- **Service — atomic, decided by the database (owner's decision, 2026-12-11):** one transaction of three steps.
  1. One conditional update on the auction row, the minimum computed **in SQL from the row's current price**, not
     from what the page or the decorator saw:
     ```
     UPDATE Auctions SET CurrentPrice = @amount, LeadingBidderId = @me, BidsCount = BidsCount + 1,
            EndsAt = CASE WHEN EndsAt < @now + @window THEN @now + @window ELSE EndsAt END
     WHERE Id = @id AND Status = Active AND IsDeleted = 0 AND EndsAt > @now
       AND (   (CurrentPrice IS NULL AND @amount >= StartingPrice)
            OR (CurrentPrice IS NOT NULL AND @amount >= CurrentPrice + <increment of CurrentPrice>))
     ```
     `<increment>` is `MinIncrement` when set, else `max(1, ceil(CurrentPrice × DefaultIncrementPercent / 100))`,
     written with `ExecuteUpdateAsync` and LINQ that EF translates on SQL Server and SQLite.
  2. 0 rows → roll back; read the auction again and answer `409` with the fresh `AuctionDetailDto`: reason
     `AuctionEnded` if it ended, else `BidTooLow` with the new minimum.
  3. 1 row → read the previous highest `AuctionBid` (its bidder is the outbid leader), insert the new `AuctionBid`,
     commit.
- **Why two parallel bids never conflict:**
  - the `UPDATE` takes an exclusive lock on the auction row, so a second bid waits until the first commits;
  - it then evaluates its `WHERE` again against the committed price (SQL Server reads the latest version of a row it
    updates, also under `READ_COMMITTED_SNAPSHOT`), so two bids of 210 cannot both pass: the second must be ≥ 220;
  - a valid higher bid is never refused because another bid arrived first (500 after 210 still passes);
  - the end's extension is in the same statement, so it never disagrees with the price;
  - the history row is written while the lock is held, so the history is strictly increasing in acceptance order and
    "the previous highest bid" is exactly the leader this bid replaced.
- **After the commit:** `AuctionOutbid` to the previous leader (not when they outbid themselves), `AuctionFirstBid`
  to the seller on the first bid.
- A leader may raise their own bid (it is still a bid; the history shows it).

## Watch
`WatchAsync` / `UnwatchAsync`: idempotent, any logged-in collector but the seller; `404` unknown auction.

## Reads
- `GetAsync(id, callerId?)`: `AuctionDetailDto` per slice 02; pseudonyms numbered by each bidder's first
  bid; the reserve, the real names and the pending decision for the seller only; the deal for its buyer and the
  seller only. A cancelled auction is still readable (its page says so).
- `ListActiveAsync`: `Active` with `EndsAt > now`, optional category (any item's bottle in it), ordered by `EndsAt`.
- `ListSellingAsync(callerId)`: the caller's auctions, all statuses, newest first.
- `ListBiddingAsync(callerId)`: auctions the caller bid on or watches, all statuses, active first.
- `ListForProductAsync(productId)`: active auctions with an item linked to that product.
- All reads project in SQL (`AsNoTracking` + `Select`).

## Tests (`AuctionServiceTests`, `AuctionValidationDecoratorTests`)
Every branch above; SQLite in-memory for the conditional updates. Must include: a bid of 210 after another of 210 →
`409 BidTooLow` with minimum 220; a bid of 500 after one of 210 → accepted; a bid at `EndsAt - 1 min` extends the
end, at `EndsAt - 3 min` does not; a bid after `EndsAt` before the job ran → `409 AuctionEnded`; a start racing an
offer's accept for the last free bottle → one `409 NoBottleLeft`; edit and cancel lose to a bid.

**Real parallelism** cannot be shown on SQLite: `VirtualBar.HttpTests` sends 20 bids at once from several collectors
on SQL Server and checks the invariants — the current price equals the highest accepted bid; each accepted bid is at
least the previous one plus the increment; `BidsCount` equals the history's rows; the leader is the last bid's
bidder; every refused bid was below the minimum at the moment it was decided (slice 06).
