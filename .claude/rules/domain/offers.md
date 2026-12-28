---
paths:
  - "**/*Offer*"
  - "**/offer*"
---

# Offer
| Property | Type | Notes |
|---|---|---|
| `BottleId` | `Guid` | FK → Bottle (`DeleteBehavior.Restrict`) |
| `BuyerId` | `Guid` | FK → AppUser |
| `SellerId` | `Guid` | FK → AppUser |
| `OfferedPrice` | `decimal` | `decimal(18,2)` |
| `Currency` | `string` | `EUR`, `GBP` or `USD`, stored upper-case (`.claude/rules/domain/currencies.md`) |
| `Message` | `string?` | Optional note from buyer |
| `Status` | `OfferStatus` | See the deal below |
| `RespondedAt` | `DateTime?` | Set when the seller accepts or declines |
| `CompletedAt` | `DateTime?` | Set when the buyer confirms receiving the bottle (#130) |
| `CancelledAt` | `DateTime?` | Set when one side cancels a deal awaiting receipt (#130) |
| `BarChoice` | `OfferBarChoice` | Whether the buyer added the bottle of a completed deal to their bar (#218) — see below |

**OfferStatus enum** (append-only, stored as int):
`Pending`, `Accepted`, `Declined`, `Withdrawn`, `AwaitingReceipt`, `Cancelled`.
- `Accepted` means a **completed deal**: the buyer confirmed receiving the bottle. Offers accepted before #130 are
  completed deals too, so they needed no update. `SalesAccepted` / `PurchasesAccepted` (badges) and the internal price
  estimate count `Accepted` only.
- `AwaitingReceipt`: the seller accepted, and one bottle is reserved for the buyer.
- `Cancelled`: a deal one side ended while it awaited receipt.

**OfferBarChoice enum** (append-only, stored as int; #218): `Added`, `Pending`, `Skipped`.
- It means something only for an `Accepted` offer.
- `Added` is `0`, the column's default, so the migration `AddOfferBarChoice` gave every existing offer `Added` with no
  data update: a deal completed before #218 put its bottle in the buyer's bar.
- `Pending`: the buyer confirmed receipt and has not answered; `Skipped`: they answered "No, thanks".

## Design
- Offers can be made on **any** non-deleted bottle, regardless of `IsForSale`, as long as one of its bottles is free
  (`Quantity - ReservedQuantity >= 1`); otherwise `409` with reason `NoBottleLeft`. The decorator checks it as a fast
  path, and `CreateAsync` checks it again while it locks the bottle row (#151, see the accept below).
- One pending offer per buyer per bottle — DB-enforced via a **filtered unique index** on `(BottleId, BuyerId)` where
  `Status = Pending AND IsDeleted = 0`.
  - The decorator's pre-check is only a friendly fast path.
  - `OfferService.CreateAsync` maps the index violation to `Conflict` when a concurrent create loses the race.
- Every state change is an **atomic conditional update** (`ExecuteUpdateAsync … WHERE Status = …`): the race loser gets
  `Conflict` and fires no notification, so an offer can never be resolved twice.
- Because of `ExecuteUpdateAsync`, `OfferServiceTests` for these paths use SQLite in-memory.
- All FK relations `DeleteBehavior.Restrict`.

### A deal in two steps (#130)
Owner decisions of 2026-11-09: the bottle moves when the buyer confirms receiving it; it then leaves the seller's bar;
either side may cancel while the deal waits, and nothing completes a deal by itself. Since #218 (2026-12-11) the bottle
enters the buyer's bar only when the buyer chooses to add it (step 3), and since #220 (2026-12-12) a bottle the buyer
already has joins that entry.
1. **The seller accepts** (`AcceptAsync`): `Pending` → `AwaitingReceipt` and the reservation in one transaction.
   - It reserves a free bottle with a conditional update on the bottle row (`WHERE Quantity - ReservedQuantity >= 1`,
     `ReservedQuantity + 1`), so two accepts racing for the last free bottle have one winner; the loser rolls its claim
     back and answers `409` (`NoBottleLeft`). The winner then declines its offer with the others.
   - A listed bottle comes off sale: `ForSaleQuantity - 1`, and the last listed one unlists the entry as
     `UnlistFromSaleAsync` does.
   - **After the commit**, with no free bottle left, the other pending offers on it are declined, each by its own
     conditional update, and the buyers it declined get `OfferDeclined`. A failure in between leaves them pending.
   - Keep the transaction to its own offer and the bottle, and never query other offers in it: declining them there made
     accepts at the same moment deadlock on SQL Server, even of two sellers, and the losers answered `500`.
   - An offer made at the same moment cannot stay pending on the sold-out bottle (#151): `CreateAsync` saves it in a
     transaction that first locks the bottle row with a conditional update that changes nothing
     (`ReservedQuantity` to itself, `WHERE Quantity - ReservedQuantity >= 1`). The accept and the create take turns on
     that row: the offer is saved before the reservation and declined with the others, or it finds no bottle free and
     answers `409` (`NoBottleLeft`), saving nothing. The owner approved this update on `Bottles` on 2026-12-02.
   - The buyer gets `OfferAccepted`. No badges yet.
2. **The buyer confirms** (`ConfirmReceiptAsync`, one transaction): `AwaitingReceipt` → `Accepted`, `CompletedAt`,
   `BarChoice` `Pending`.
   - The seller's entry loses the bottle (`Quantity - 1`, `ReservedQuantity - 1`) and is soft-deleted with its last one,
     so its likes, comments and reviews leave the product page with it.
   - The buyer gets a copy (through `BottleTransfer`, shared with auctions, #215): name, distillery and product (left
     out if deleted), category, region, country, age, vintage, ABV, volume, barcode (recorded for the product,
     `ProductBarcodeRecorder`), condition and limited flag; `Quantity` 1, not for sale, `AcquiredFromOfferId` = the
     offer. The seller's `Description` stays with the seller.
   - The copy is saved **soft-deleted** (#218): no bar, total, badge or product page shows it until the buyer adds it.
     Made now, it is the bottle as sold, whatever the seller changes or deletes later.
   - After the commit, the cover image: an upload under `/uploads/bottles/` is copied to a new file, so the seller
     deleting theirs cannot take the buyer's; any other URL is kept. A path that leaves the uploads folder, or a
     missing file, gives no image; a failure is logged, the deal stays complete.
   - The seller gets `SaleCompleted`, the buyer `AddToBarOffered` (the question), and the badges are evaluated:
     `OfferAccepted` for both.
3. **The buyer chooses** (#218, owner decisions of 2026-12-11), with no deadline:
   - `AddToBarAsync` (`Pending` or `Skipped` → `Added`, one transaction): the bottle goes into the buyer's bar through
     `BottleTransfer.AddToBuyersBarAsync`, shared with auctions:
     - **the same bottle** (#220): a live entry of the buyer's with the same `ProductId`, `VintageYear` (both empty
       counts as the same) and `Condition` takes it, `Quantity + 1`, the oldest such entry (`CreatedAt`, then `Id`)
       that stays within `BottleLimits.MaxQuantity`. The copy stays hidden as the record of the purchase, and the entry
       keeps its own origin, so this purchase gives it no "Купена от"; it keeps its place on the shelf, its listing
       and its reservations;
     - otherwise (no product, no such entry, or the entry removed or filled in the meantime) the copy is restored
       (`IsDeleted` false) with `CreatedAt` set to now, so it is the buyer's newest bottle;
     - no hidden copy left → `409` ("The bought bottle is no longer there."), and the choice rolls back.
   - Then the buyer's followers get `NewBottleFromFollowing` about the entry the bottle went into, and the buyer's
     badges are evaluated (`BottleAdded`); bottle badges sum `Quantity`, so a joined bottle counts like a new one.
   - `SkipAddToBarAsync` (`Pending` → `Skipped`): nothing else changes, and "Add to bar" stays on the Offers page.
   - An added bottle cannot be taken back here; the buyer removes it from the bar like any other.
4. **Either side cancels** (`CancelAsync`) while it awaits receipt: `AwaitingReceipt` → `Cancelled`, `CancelledAt`,
   `ReservedQuantity - 1`. The bottle stays with the seller, off sale; the other side gets `DealCancelled`.

### Error reason
`OfferErrorReasons.NoBottleLeft` (`VirtualBar.Application/Common/OfferErrorReasons.cs`) is the `reason` of the `409`
"No bottle left to sell." (`OfferService.NoBottleLeftMessage`), on create and on accept; the offers page shows
`offers.errorNoBottleLeft` for it.

## API endpoints (`/api/offers`, all require `[Authorize]`)
Every answer with an offer carries its bottle's `BottleName` and `ProductBrand`, the brand of the bottle's non-deleted
catalog product, falling back to its non-deleted distillery, or null (#287, `ProductMapping.BrandOf`).
- `POST /api/offers` — buyer creates offer; `409` a pending offer exists, or no bottle is free (`NoBottleLeft`)
- `GET /api/offers/received` — seller views received offers
- `GET /api/offers/sent` — buyer views sent offers (the receipt reminder reads it too)
- `PATCH /api/offers/{id}/accept` — seller accepts; `409` not pending, or no bottle is free (`NoBottleLeft`)
- `PATCH /api/offers/{id}/decline` — seller declines
- `PATCH /api/offers/{id}/withdraw` — buyer withdraws
- `PATCH /api/offers/{id}/confirm-receipt` — the buyer only (`403` otherwise); `409` not awaiting receipt
- `PATCH /api/offers/{id}/cancel` — the buyer or the seller (`403` otherwise); `409` not awaiting receipt
- `PATCH /api/offers/{id}/add-to-bar` — the buyer only (`403` otherwise); `409` not completed, or already added
  (`OfferService.NotAwaitingBarChoiceMessage`) (#218)
- `PATCH /api/offers/{id}/skip-add-to-bar` — the buyer only (`403` otherwise); `409` not completed, or already
  answered (#218)
- `POST /api/offers/{id}/rating` and `PUT /api/offers/{id}/rating` — the buyer or the seller rates the other side of a
  deal that ended, or changes a hidden rating (#128); see `.claude/rules/domain/deal-ratings.md`.
- The received and sent lists carry, for each offer, `RatingClosesAt` (the rating window after the deal ended, null otherwise)
  and `MyRating`, the caller's own rating of the deal (#128).

## Frontend
- **"ОФЕРТИ"** (`OffersPage`): received `Pending` offers have "Приеми" with what accepting does (`offers.acceptHint`)
  and "Откажи"; `AwaitingReceipt` shows "Откажи сделката" to the seller, and "Получих бутилката" plus "Откажи сделката"
  to the buyer. Each step refreshes the offers, the bars, the marketplace and the collection values.
- The offers page and the receipt reminder name a catalog bottle with its brand, once: "Lagavulin · 16 Year Old" (#287,
  `withBrand`). The notifications about an offer keep the plain name (`.claude/rules/domain/notifications.md`).
- A completed purchase not yet in the bar shows `AddToBarChoice` to the buyer (#218): "Да добавя ли бутилката в бара
  ти?" with "Добави в бара" and "Не, благодаря"; after "No" only "Добави в бара" stays (`offers.skippedHint`). The
  notification bell offers the same choice (`.claude/rules/frontend/shared-components.md`), and the auction page uses
  the same component for a won lot (#215).
- The deal's rating ("Оцени") is `DealRatingSection`, shared with the auction page
  (`.claude/rules/domain/deal-ratings.md`).
- **The receipt reminder** (`ReceiptReminder`, `.claude/rules/frontend/shared-components.md`): after login, and when the
  app opens with a saved session, a buyer with offers `AwaitingReceipt` is asked "Получи ли бутилката?", about those
  waiting then: an offer accepted later in the session waits for the next one (#235).

## Related rules
- `OfferService` sends `OfferReceived`, `OfferAccepted`, `OfferDeclined`, `SaleCompleted`, `DealCancelled`,
  `AddToBarOffered` and, on `AddToBarAsync`, `NewBottleFromFollowing` (`.claude/rules/domain/notifications.md`).
- `ConfirmReceiptAsync` evaluates the badges of seller and buyer (`OfferAccepted`), and `AddToBarAsync` the buyer's
  (`BottleAdded`, `.claude/rules/domain/badges.md`).
- The reservation and the moved bottle: `ReservedQuantity` and `AcquiredFromOfferId` (`.claude/rules/domain/bottles.md`).
- Completed deals feed the internal price estimate (`.claude/rules/domain/pricing.md`).
- `CreateAsync` accepts only the supported currencies (`.claude/rules/domain/currencies.md`).
- A deal that ended, completed or cancelled, can be rated by both sides within the rating window, 14 days by default
  (`.claude/rules/domain/deal-ratings.md`).
- An auction's sale walks the same steps through `AuctionDeal`, on the same `BottleReservations` and `BottleTransfer`
  helpers and the same `OfferBarChoice`; offers themselves do not change (`.claude/rules/domain/auctions.md`).
