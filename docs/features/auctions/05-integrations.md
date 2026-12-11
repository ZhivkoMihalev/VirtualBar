# 05 — Integrations: notifications, wish list, badges, price, ratings, the bar

> Depends on: **04** · Read `00-OVERVIEW.md` first.

## Notifications
- The types of overview §5, each sent **after** its commit, from the slice that owns the step.
- The text names the auction's title (the `name` argument of `CreateAsync` / `CreateBulkAsync`).
- `ResourceId` is the auction for every auction type and for `SaleCompleted` / `DealCancelled` / `DealRated` of an
  auction deal. The frontend tells an auction from an offer by the type, and for the three shared types by a new
  `ResourceKind` on `NotificationDto` (`Offer`, `Auction`, `Bottle`…, computed from the type and the stored id), so no
  existing notification changes.

## Wish list
- On start, every collector (not the seller) whose wish matches **any** item gets one `WishListMatch` for the auction,
  with the same matching as a listed bottle (product, distillery, category — `.claude/rules/domain/wish-list.md`).
- Move the matching query out of `BottleService` into a helper both use, so the rule stays in one place.

## Badges
- `BadgeCountKind.SalesAccepted` / `PurchasesAccepted` count completed offers **plus** completed auction deals (as
  seller / as buyer), each deal once whatever its number of bottles.
- `AuctionsSold` counts the seller's completed auction deals.
- `AuctionDealService.ConfirmReceiptAsync` evaluates `OfferAccepted` for both sides (the existing trigger, which now
  counts both kinds), `AuctionSold` for the seller and `BottleAdded` for the buyer.

## Price estimate
`InternalMarketPriceProvider` adds completed auction deals whose auction has exactly one item with `Quantity` 1, at the
deal's `Price` and currency, keyed like that bottle (`PriceKey.ForBottle`). Anything larger is left out (#215,
decision 11).

## Deal ratings
- `DealRatingService`, `DealRatingQueries` and the window logic accept an auction deal: `Completed` with
  `CompletedAt`, or `Cancelled` with `CancelledAt`. `Offered`, `Declined` and `Expired` deals cannot be rated.
- New endpoints in slice 06: `POST` / `PUT /api/auctions/deals/{dealId}/rating`.
- `DealRatingDto` says which kind of deal it was and its title (the bottle name or the auction title).
- The summaries count both kinds.

## The bar tag and the product page
- `BottleDto` gets `AuctionId?`: the active auction holding this entry, for everyone (auctions are public).
- `ProductDetailDto` gets `Auctions` (`AuctionCardDto[]`, from `ListForProductAsync`, at most 10).

## Tests
Extend `BadgeServiceTests`, `InternalMarketPriceProviderTests`, `DealRatingServiceTests`, `WishListServiceTests` and
`ProductCatalogServiceTests` for every new branch; an integration test in `VirtualBar.Tests/Integration/` for
start → bid → close → confirm → badges + notifications.
