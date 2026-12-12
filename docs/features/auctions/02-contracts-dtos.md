# 02 — Contracts & DTOs

> Depends on: **01** · Read `00-OVERVIEW.md` first.

## Goal
The requests, DTOs, error reasons, options and interfaces in `VirtualBar.Application`, so slices 03–06 build against
them.

## Requests
- `StartAuctionRequest`: `Title?`, `Description?`, `Currency`, `StartingPrice`, `MinIncrement?`, `ReservePrice?`,
  `DurationDays`, `Items` (`[{ BottleId, Quantity }]`), `AcceptLegalNotice`.
- `EditAuctionRequest`: `Title`, `Description?`, `StartingPrice`, `MinIncrement?`, `ReservePrice?`.
- `PlaceBidRequest`: `Amount`. Nothing else: the database decides against the current price (overview §11.3).
- `AuctionListQuery`: `Category?`, `Page`, `PageSize` (clamped 1–48, default 24).

## DTOs
- `AuctionCardDto`: `Id`, `Title`, `CoverImageUrl` (the first item's cover), `BottlesCount`, `Currency`,
  `CurrentPrice` (or the starting price), `BidsCount`, `EndsAt`, `Status`, and in the Selling and Bidding lists only
  `Deal` (`AuctionDealDto?`, as in the detail), so the tabs show a deal's next step (slice 07) and the bell knows
  whether a received lot is in the bar yet (slice 08).
- `AuctionDetailDto`: the card fields plus `Description`, `Seller` (id, name, avatar, `RatingSummaryDto?` for a
  logged-in caller), `Items` (`AuctionItemDto`: bottle id, name, distillery, product id, category, volume, cover,
  quantity), `StartingPrice`, `MinIncrement` (the effective one), `NextMinimumBid`, `ReserveMet` (`bool?`: null
  without a reserve), `ReservePrice` (the seller only), `Bids` (`AuctionBidDto`: `Amount`, `PlacedAt`,
  `BidderLabel` — "Наддаващ N" as a number `BidderNumber`, the real name for the seller only, `IsMine`),
  `IsLeading`, `IsWatching`, `CanEdit` (seller, no bid), `ServerNow`, `Deal` (`AuctionDealDto?`, for its
  buyer and the seller only), `PendingSellerDecision` (seller only: the next bidder and their price, or null).
- `AuctionDealDto`: `Id`, `BuyerId`, `BuyerDisplayName`, `Price`, `Status`, `BarChoice` (overview §11.8),
  `AnswerDueAt`, `SellerDecisionDueAt`, `RatingClosesAt`, `MyRating` (as `OfferDto` does).
- `AuctionListDto`: `{ Items, HasMore }` (the `pageSize + 1` rule).

## Error reasons
`AuctionErrorReasons` in `VirtualBar.Application/Common`, API contract, never renamed:
`NoBottleLeft` (a bottle of the lot is no longer free), `BidTooLow` (below the minimum: `400` from the decorator's
fast path, `409` with the fresh auction when another bid raised the price first), `AuctionEnded`, `TooManyRunning`, `HasBids`
(edit or cancel after a bid).

## Options
`AuctionOptions` (`SectionName = "Auctions"`) with the settings and defaults of overview §7, `Min…`/`Max…` constants
for the startup guard.

## Interfaces
- `IAuctionService`: `StartAsync`, `EditAsync`, `CancelAsync` (seller), `AdminCancelAsync`, `PlaceBidAsync`,
  `WatchAsync`, `UnwatchAsync`, `GetAsync`, `ListActiveAsync`, `ListSellingAsync`, `ListBiddingAsync`,
  `ListForProductAsync`.
- `IAuctionDealService`: `ConfirmReceiptAsync`, `CancelAsync`, `OfferNextAsync` (seller), `ReleaseAsync` (seller),
  `AcceptOfferAsync`, `DeclineOfferAsync` (next bidder), `AddToBarAsync`, `SkipAddToBarAsync` (buyer).
- `IAuctionCloser` (used by the job): `CloseEndedAsync`, `SendEndingSoonAsync`, `ExpireDecisionsAsync`, each
  returning how many it handled.

## Done when
`dotnet build` → 0 errors.
