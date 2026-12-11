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
- **Service**, one transaction: for each item, ordered by `BottleId`, a conditional update
  `ReservedQuantity + q WHERE Quantity - ReservedQuantity >= q AND IsDeleted = 0`; a 0-row result rolls back →
  `409 NoBottleLeft`. A listed bottle loses the reserved part of `ForSaleQuantity` and is unlisted with its last
  listed one, as an offer's accept does. Then the auction (`Active`, `StartsAt = now`, `EndsAt = now + days`,
  `TermsAcceptedAt = now`) and its items.
- **After the commit:** `AuctionStarted` to followers, `WishListMatch` (slice 05).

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
- **Service:** one conditional update on the auction row:
  `CurrentPrice = @amount, LeadingBidderId = @me, BidsCount + 1, Version + 1,
  EndsAt = CASE WHEN EndsAt < now + window THEN now + window ELSE EndsAt END
  WHERE Id = @id AND Status = Active AND EndsAt > now AND Version = @seenVersion`.
  0 rows → `409 Outbid` with the fresh auction, so the page shows the new price. Then insert the `AuctionBid`.
  Update and insert in one transaction.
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
Every branch above; SQLite in-memory for the conditional updates. Must include: two bids with the same
`SeenVersion` → one `409 Outbid`; a bid at `EndsAt - 1 min` extends the end, at `EndsAt - 3 min` does not; a start
racing an offer's accept for the last free bottle → one `409 NoBottleLeft`; edit and cancel lose to a bid.
