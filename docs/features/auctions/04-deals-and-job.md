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
  `Completed`, `CompletedAt`; for each item the seller's entry loses `Quantity` and `ReservedQuantity` by the item's
  quantity and is soft-deleted with its last bottle; the buyer gets one entry per item, with the item's quantity,
  through the shared **`BottleTransfer`** helper of PR 0 (`AcquiredFromAuctionDealId` set). After the commit: the
  image copies, `AuctionSaleCompleted` to the seller,
  `NewBottleFromFollowing` to the buyer's followers (once per lot), the badges (slice 05).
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

## Expire (`ExpireDecisionsAsync`)
- An `Offered` deal past `AnswerDueAt` → `Expired`; the seller's next decision is due in `DecisionHours`;
  `AuctionLotOfferAnswered`.
- A pending seller decision past its due time → `SellerDecidedAt` stamped and the bottles freed; the seller gets
  `AuctionEnded` ("the lot went back to your bar").
- Both by conditional updates; a deal awaiting receipt never expires.

## Freeing the bottles
`BottleReservations` (PR 0), used by cancel, unsold, release and expiry: for each item `ReservedQuantity - q` (never
below 0), in `BottleId` order, in the caller's transaction. The bottles stay off sale, as after a cancelled offer.

## Tests (`AuctionCloserTests`, `AuctionDealServiceTests`, `AuctionDealValidationDecoratorTests`,
`AuctionCloseJobTests`)
Every branch. Must include: the reserve exactly met → sold; one below → unsold; two closers on one auction → one deal,
one set of notifications; the full chain winner backs out → next offered → declines → third offered → accepts →
confirms, with the bottles in the third bidder's bar and the reservations back to 0; the seller's decision expiring
frees the bottles; a lot of two entries (2 + 1 bottles) moves as two entries with those quantities.
