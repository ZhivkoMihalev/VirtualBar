# 01 — Domain & Migration

> Depends on: **PR 0, #218 and #220 merged** · Read `00-OVERVIEW.md` first (§3 is the data model).

## Goal
The entities, enums and EF configuration of the auction, the changes to `DealRating` and `Bottle`, and one additive
migration.

## Build new
1. **Enums** in `VirtualBar.Domain/Enums/`, append-only: `AuctionStatus`, `AuctionDealStatus`. `AuctionDeal.BarChoice`
   reuses the existing `OfferBarChoice` (overview §3): no new enum for it.
2. **Entities** in `VirtualBar.Domain/Entities/`, one type per file, one blank line between properties:
   `Auction`, `AuctionItem`, `AuctionBid`, `AuctionWatch`, `AuctionDeal` — the properties of overview §3, with their
   navigation properties (`Auction.Items`, `Auction.Bids`, `Auction.Deals`, `Auction.Seller`, …).
3. **`AppDbContext`**: `DbSet`s `Auctions`, `AuctionItems`, `AuctionBids`, `AuctionWatches`, `AuctionDeals`, and their
   configuration:
   - `decimal(18,2)` on every amount; `Currency` `nvarchar(3)`; `Title` `nvarchar(150)`; `Description`
     `nvarchar(2000)`;
   - the indexes of §3, including the filtered unique index on `AuctionDeals.AuctionId` for the open deal and the
     unique `(AuctionId, BuyerId)`;
   - `Restrict` on every FK (the global rule).

## Extend
1. **`DealRating`**: `OfferId` → `Guid?`; add `AuctionDealId` `Guid?` + navigation; a check constraint
   `CK_DealRatings_OneDeal`: `(OfferId IS NULL) <> (AuctionDealId IS NULL)`; filtered unique index
   `(AuctionDealId, RaterId)` `WHERE [AuctionDealId] IS NOT NULL AND [IsDeleted] = 0`. The existing index on
   `(OfferId, RaterId)` gets `[OfferId] IS NOT NULL` added to its filter.
2. **`Bottle`**: `AcquiredFromAuctionDealId` `Guid?` + FK.
3. **`NotificationType`**: append, in this order, `AuctionStarted`, `AuctionFirstBid`, `AuctionOutbid`,
   `AuctionEndingSoon`, `AuctionWon`, `AuctionLost`, `AuctionEnded`, `AuctionCancelled`, `AuctionBuyerBackedOut`,
   `AuctionLotOffered`, `AuctionLotOfferAnswered`, `AuctionWishListMatch`, `AuctionSaleCompleted`,
   `AuctionDealCancelled`, `AuctionDealRated`, `AuctionAddToBarOffered` (overview §5).
4. **Badges**: append `FirstAuctionSold`, `Auctioneer5` to `BadgeType`; `AuctionSold` to `BadgeTrigger`;
   `AuctionsSold` to `BadgeCountKind`; two rows in `BadgeCatalog` (thresholds 1 and 5).

## Migration
`dotnet ef migrations add AddAuctions --project VirtualBar.Infrastructure --startup-project VirtualBar.Api`
- Only `CreateTable`, `AddColumn`, `CreateIndex`, `AddCheckConstraint`, and `AlterColumn` of `DealRatings.OfferId` to
  nullable, plus the rebuilt filter of its index. Read the generated file: nothing dropped, nothing updated. The
  **Migration guard** (`.claude/rules/ci/migration-guard.md`) must pass without the `db-destructive-approved` label;
  if it flags the index rebuild, stop and ask the owner.

## Done when
- `dotnet build` → 0 errors; the migration applies on a copy of the dev database and on an empty one.
- A test checks that every `BadgeType` appears exactly once in `BadgeCatalog` (the existing test, now 24).
