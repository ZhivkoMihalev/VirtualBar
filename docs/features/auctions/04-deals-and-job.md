# 04 — Closing, deals, the next bidder and `AuctionCloseJob`

> Depends on: **03** · Read `00-OVERVIEW.md` first (§4 is the flow).

## Goal
What happens from the end of an auction to the bottles in the buyer's bar: `AuctionCloser`, `AuctionDealService` +
`AuctionDealValidationDecorator`, and the hosted `AuctionCloseJob`.
- `AuctionCloser` is called only by the job and takes no user input, so it has **no decorator** (overview §11.5).
  Each auction or deal is handled in its own transaction and `try/catch`: a failure is logged with the auction's id
  and the batch goes on, so one broken auction never stops the others.

## `AuctionCloseJob`
A `BackgroundService` like `PreWarmRefreshJob`: every `JobIntervalSeconds` it opens a scope and calls, in order,
`CloseEndedAsync`, `SendEndingSoonAsync`, `ExpireDecisionsAsync`. An exception is logged and the loop goes on.

## Close (`CloseEndedAsync`)
For each auction `Active` with `EndsAt ≤ now` (a batch of at most 100, oldest first), on its own:
- **Sold** — a bid exists and the reserve is null or ≤ `CurrentPrice`: one transaction with a conditional update
  `Status = Sold, EndedAt = now WHERE Status = Active AND EndsAt <= now`, and a new `AuctionDeal` (leader,
  `CurrentPrice`, `AwaitingReceipt`, `AcceptedAt = now`). Then `AuctionWon`, `AuctionLost`, `AuctionEnded`.
- **Unsold** — no bid, or the reserve not met: `Status = Unsold`, `EndedAt`, and the bottles freed in one transaction.
  Then `AuctionEnded` to the seller and `AuctionLost` to the bidders.
- A 0-row update (another instance closed it) sends nothing.

## Ending soon (`SendEndingSoonAsync`)
`Active`, `EndingSoonSentAt` null, `EndsAt - EndingSoonMinutes ≤ now < EndsAt`: a conditional update sets
`EndingSoonSentAt`; on 1 row, `AuctionEndingSoon` to the distinct bidders and watchers, the seller left out. A late
bid that moves the end does not send it again.

## The deal (`AuctionDealService`)
- **`ConfirmReceiptAsync(dealId)`** — the buyer only (`403`), `AwaitingReceipt` (`409`). One transaction:
  `Completed`, `CompletedAt`, `BarChoice = Pending`; for each item the seller's entry loses `Quantity` and
  `ReservedQuantity` by the item's quantity and is soft-deleted with its last bottle; the buyer gets one entry per item,
  with the item's quantity, through the shared **`BottleTransfer`** helper of PR 0 (`AcquiredFromAuctionDealId` set).
  - The buyer's copies are saved **soft-deleted** (overview §11.8), as an offer's copy since #218: no bar, total, badge
    or product page shows them until the buyer adds the lot. Made now, they are the bottles as sold.
  - After the commit: the image copies, `AuctionSaleCompleted` to the seller, `AuctionAddToBarOffered` to the buyer
    (`CreateSystemAsync`), the badges (slice 05). No `NewBottleFromFollowing` yet: it waits for the add.
- **`CancelAsync(dealId)`** — buyer or seller (`403`), `AwaitingReceipt` (`409`): `Cancelled`, `CancelledAt`,
  `CancelledByBuyer`. `AuctionDealCancelled` to the other side.
  - By the **seller**: the bottles are freed in the same transaction; the lot is over.
  - By the **buyer**: the bottles stay reserved; `SellerDecisionDueAt = now + DecisionHours`;
    `AuctionBuyerBackedOut` to the seller, naming the next bidder and their price, or saying there is none.
- **`OfferNextAsync(auctionId)`** — the seller (`403`), with a decision pending (`409`), and a next bidder: the highest
  bidder (by their highest bid, then the earliest) with no deal on this auction yet (`409` if none). One transaction:
  stamp `SellerDecidedAt` on the deal that led here (conditional on it being null — a race loses with `409`); a new
  deal `Offered`, `OfferedAt`, `AnswerDueAt = now + DecisionHours`, `Price` = their highest bid. Then
  `AuctionLotOffered` to that bidder.
- **`ReleaseAsync(auctionId)`** — the seller, with a decision pending: stamp `SellerDecidedAt`, free the bottles.
- **`AcceptOfferAsync(dealId)`** — its buyer, `Offered`, `AnswerDueAt > now`: `AwaitingReceipt`, `AcceptedAt`;
  `AuctionLotOfferAnswered` to the seller. From here the deal is like the winner's.
- **`DeclineOfferAsync(dealId)`** — its buyer, `Offered`: `Declined`; the seller's next decision is due in
  `DecisionHours`; `AuctionLotOfferAnswered`.

## Adding the lot to the bar (overview §11.8)
As `OfferService.AddToBarAsync` / `SkipAddToBarAsync` (`.claude/rules/domain/offers.md`), for the whole lot at once,
with no deadline. The decorator answers `404` for an unknown deal and `403` for anyone but its buyer.
- **`AddToBarAsync(dealId)`** — `Completed` with `BarChoice` `Pending` or `Skipped` (`409` otherwise, so also when
  already added). One transaction: a conditional update `BarChoice = Added`, then each hidden copy with
  `AcquiredFromAuctionDealId = dealId` goes into the buyer's bar through the `BottleTransfer` step of #220:
  - the buyer has a matching entry (same `ProductId`, `VintageYear` and `Condition`; the oldest of several): its
    `Quantity` grows by the copy's quantity, and the copy stays hidden as the record of the purchase;
  - otherwise the copy is restored (`IsDeleted` false, `DeletedAt` null, `CreatedAt` = now, so it is among the buyer's
    newest bottles);
  - no hidden copy for the deal → `409` and a rollback.
- After the commit: `NewBottleFromFollowing` to the buyer's followers, once per lot (overview §5), and the buyer's
  badges (`BottleAdded`, slice 05).
- **`SkipAddToBarAsync(dealId)`** — `Completed` with `BarChoice` `Pending` (`409` otherwise): `BarChoice = Skipped`,
  nothing else; "Добави в бара" stays on the auction page and in the Bidding tab.
- An added lot cannot be taken back here; the buyer removes a bottle from the bar like any other.

## Expire (`ExpireDecisionsAsync`)
- An `Offered` deal past `AnswerDueAt` → `Expired`; the seller's next decision is due in `DecisionHours`;
  `AuctionLotOfferAnswered`.
- A pending seller decision past its due time → `SellerDecidedAt` stamped and the bottles freed; the seller gets
  `AuctionEnded` ("the lot went back to your bar").
- Both by conditional updates; a deal awaiting receipt never expires, nor does the buyer's bar choice.

## Freeing the bottles
`BottleReservations` (PR 0), used by cancel, unsold, release and expiry: for each item `ReservedQuantity - q` (never
below 0), in `BottleId` order, in the caller's transaction. The bottles stay off sale, as after a cancelled offer.

## Tests (`AuctionCloserTests`, `AuctionDealServiceTests`, `AuctionDealValidationDecoratorTests`,
`AuctionCloseJobTests`)
Every branch. Must include: the reserve exactly met → sold; one below → unsold; two closers on one auction → one deal,
one set of notifications; the full chain winner backs out → next offered → declines → third offered → accepts →
confirms → adds to the bar, with the bottles in the third bidder's bar and the reservations back to 0; the seller's
decision expiring frees the bottles; a lot of two entries (2 + 1 bottles) moves as two hidden entries with those
quantities, and one add shows both.
- Part of an entry: a seller with 3 bottles of an entry auctions 2. While the auction runs the entry shows 3 with 2
  reserved, and its free bottle can still take an offer. After the confirm the entry is still in the seller's bar with
  `Quantity` 1 and `ReservedQuantity` 0; an entry whose every bottle was in the lot is soft-deleted. Unsold, cancelled
  or released, the entry keeps its 3 bottles with `ReservedQuantity` back to 0.
- The bar choice: confirming leaves every copy hidden, asks the buyer and notifies no follower; add restores every copy
  and sends `NewBottleFromFollowing` once; a second add → `409`; skip, then add → added; skip after add → `409`; the
  seller adding or skipping → `403`; add on a deal not `Completed` → `409`.
- Joining (#220): a lot of two entries, one matching an entry of the buyer's (sealed, same product and vintage, 1
  bottle) and one not, added at once → the matching entry has 1 + the item's quantity and no second entry of it
  appears, the other is a new entry; an item that differs in condition or vintage, or is not linked to the catalog,
  becomes a new entry; the follower notification points at the entry of the lot's first bottle.
