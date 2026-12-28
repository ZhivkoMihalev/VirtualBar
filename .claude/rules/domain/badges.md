---
paths:
  - "**/*Badge*.cs"
  - "**/BadgeChip*"
  - "**/badges*"
---

# UserBadge
Composite PK: `(UserId, Badge)`. No `BaseEntity`. FK → AppUser (`DeleteBehavior.Restrict`); index on `UserId` for
profile/public-bar reads.
| Property | Type |
|---|---|
| `UserId` | `Guid` |
| `Badge` | `BadgeType` |
| `AwardedAt` | `DateTime` |

## Design (badges / achievements)
- The catalog lives in **code**, not the DB (the `FlavorTag` pattern):
  - `BadgeType` enum (**24 members, append-only — never rename/reorder**; stored int values and i18n keys depend on the
    names);
  - `BadgeTrigger` (8) + `BadgeCountKind` (11) enums;
  - static `BadgeCatalog` in `VirtualBar.Domain/Common/` (`BadgeDefinition(Type, Trigger, CountKind, Threshold)`
    records, `All`, `ForTrigger`).
- Names/descriptions are frontend-translated.
- Awards are **permanent** — never revoked when counts later drop (unlike/unfollow/delete/unlist).

## The 24 badges
Every bottle count below sums `Bottle.Quantity`, so one ×5 entry counts as five bottles.
- `FirstBottle` + `Collector5/10/25/50/100` (bottles ≥ 1/5/10/25/50/100)
- `Explorer3/5` (distinct categories)
- `LimitedHunter` (5 limited bottles)
- `Liked10/50/100` (likes received on own bottles)
- `FirstFollower`/`Popular10`/`Influencer50` (followers 1/10/50)
- `FirstListing` (bottles currently on offer ≥ 1 — sums `ForSaleQuantity`, so a partly-listed stack counts only what is
  actually for sale)
- `FirstSale`/`FirstPurchase` (completed deals as seller/buyer: offers `Accepted` once the buyer confirmed receipt, #130,
  and auction deals `Completed`, #215; each deal once, whatever its bottles)
- `FirstAuctionSold`/`Auctioneer5` (auctions sold 1/5, #215 — `AuctionsSold` counts the seller's `Completed` auction
  deals)
- `FirstCatalogProduct` (own product requests approved by an admin ≥ 1 — counts `Status = Approved`, so linking to an
  existing catalog product counts exactly like creating a new one)
- `FirstReview`/`Reviewer10`/`Reviewer50` (reviews written 1/10/50, #125 — `ReviewsWritten` counts the user's live
  reviews of live bottles, their own bottles included, as the feed shows them)

## Award engine — `IBadgeService.EvaluateAsync(userId, trigger, cancellationToken)`
`BadgeService` + `BadgeValidationDecorator`.
- Evaluate-on-trigger, uniform `count >= threshold`, no background job — any relevant action awards **everything
  missed** (lazy catch-up).
- Returns `Task` (not `Result<T>`), not controller-exposed; the entire body is `try/catch` → `LogError` — a badge bug
  never breaks the host operation.
- Called as one awaited line **after** the operation's own `SaveChangesAsync` + notification, at these hook sites:
  - `AddBottleAsync` (`BottleAdded`);
  - `ListForSaleAsync` (`BottleListed`);
  - `LikeAsync` (`LikeReceived` → the bottle **owner**);
  - `FollowAsync` (`FollowerGained` → the **followed** user);
  - `OfferService.ConfirmReceiptAsync` (`OfferAccepted` ×2 — seller and buyer; winning path only). A deal counts once
    the buyer confirms receiving the bottle, not when the seller accepts (#130, `.claude/rules/domain/offers.md`);
  - `OfferService.AddToBarAsync` (`BottleAdded` → the **buyer**, #218): the bought bottle counts only once the buyer
    adds it to their bar, never on the confirm, which leaves it hidden; the `Conflict` paths return before it;
  - `AuctionDealService.ConfirmReceiptAsync` (`OfferAccepted` ×2 — seller and buyer — and `AuctionSold` → the seller,
    #215) and `AuctionDealService.AddToBarAsync` (`BottleAdded` → the buyer), as for offers;
  - `ProductRequestService.ApproveAsync` (`ProductRequestApproved` → the **requester**, never the admin; the
    `Conflict` race path returns before it);
  - `BottleReviewService.AddReviewAsync` (`ReviewWritten` → the **reviewer**, #125). Only a new review: an update or a
    delete never raises the count, and the `Conflict` race path returns before it.
- A collector who wrote reviews before #125 gets the review badges with their next review (the lazy catch-up above),
  not before: there was no backfill.
- Idempotency: awards go **one at a time** (`Add` → `SaveChangesAsync` → notification); a concurrent duplicate loses on
  the composite PK, skips its notification and goes on (`.claude/rules/backend/concurrency.md`).
- Earning fires `NotificationType.BadgeEarned` via `CreateSystemAsync` with `ResourceId = null`,
  `ResourceName = badgeType.ToString()` (the frontend translates the badge name from it).

## API endpoints (`/api/badges`)
- `GET /api/badges/user/{userId}` — `[AllowAnonymous]` (public bars are public); earned badges only, newest first;
  `404` unknown user
- `GET /api/badges/progress` — `[Authorize]`; all 24 catalog entries with `current`/`threshold`/`earned`/`awardedAt`
  for the **current** user (own-only — never exposed for other users)

## Related rules
- The hook sites live in the features' services: `.claude/rules/domain/bottles.md` (add, list, like),
  `.claude/rules/domain/follows.md`, `.claude/rules/domain/offers.md`, `.claude/rules/domain/catalog.md` (approve),
  `.claude/rules/domain/reviews.md` (a new review), `.claude/rules/domain/auctions.md` (a sold lot).
- Earning a badge sends `BadgeEarned` through `CreateSystemAsync` (`.claude/rules/domain/notifications.md`).
- In the frontend: `BadgeChip` on the profile and the public bar (`.claude/rules/frontend/shared-components.md`);
  `FirstAuctionSold` and `Auctioneer5` show a gavel and a hall (`Gavel`, `Landmark`).
- `e2e/badges.spec.ts` counts the profile's chips from the `badges` translations, so a new badge does not break it
  (#230).

Design record (the spec, written before the code): `docs/features/badges/`.
