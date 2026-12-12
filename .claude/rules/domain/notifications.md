---
paths:
  - "**/*Notification*"
  - "**/notification*"
---

# Notification
| Property | Type | Notes |
|---|---|---|
| `UserId` | `Guid` | FK → AppUser (recipient) |
| `Type` | `NotificationType` | See enum below |
| `ActorId` | `Guid` | FK → AppUser (who triggered it) |
| `ActorDisplayName` | `string` | Denormalised — avoids join on read |
| `ResourceId` | `Guid?` | Bottle ID (for bottle-related types) or Message ID |
| `ResourceName` | `string?` | Bottle name (for bottle-related types) — see below |
| `IsRead` | `bool` | |

Both FK relations use `DeleteBehavior.Restrict`. Composite index on `(UserId, IsDeleted, CreatedAt)`.

## A bottle's name with its brand (#179)
- `NewBottleFromFollowing`, `BottleListedForSale` and `WishListMatch` tell other collectors about someone's bottle.
  They name it through `BottleNotificationName.OfAsync`.
- A bottle linked to a live product is named with the product's brand: "Lagavulin · 16 Year Old". The catalog's names
  often leave the brand out, and a bottle picked from the catalog takes the product's name.
  - The brand falls back to the live distillery's name, as `ProductMapping` does.
  - A name that already starts with the brand (case ignored, "Roku Gin") is left as it is. The frontend follows the
    same rule wherever it names a catalog product with its brand (`src/lib/productName.ts`): a wish's card (#181), the
    catalog card and the product page (#183), the home feed's review card, the admin's barcodes and the product picker
    (#189).
  - So is the name of an unlinked bottle, or of a bottle whose product is deleted or has neither a brand nor a live
    distillery.
- Every other notification keeps the bottle's plain name. It reaches the bottle's owner (`BottleLiked`,
  `BottleCommented`, `OfferReceived`, `BottleReviewed`, `SaleCompleted`), or a collector already in a deal for it
  (`OfferAccepted`, `OfferDeclined`, `DealCancelled`, `DealRated`, `AddToBarOffered`).
- `ResourceName` is stored, so a notification sent before #179 keeps the name it was sent with.

## NotificationType enum
| Value | Triggered by |
|---|---|
| `BottleLiked` | `BottleLikeService.LikeAsync` |
| `BottleCommented` | `BottleCommentService.AddCommentAsync` |
| `NewFollower` | `UserFollowService.FollowAsync` |
| `NewMessage` | `MessageService.SendAsync` |
| `NewBottleFromFollowing` | `BottleService.AddBottleAsync` — fan-out to all followers; also `OfferService.AddToBarAsync` when a buyer adds a bought bottle to their bar (#130, #218), `ResourceId` = the entry it went into, theirs of the same bottle or the copy (#220) |
| `BottleListedForSale` | `BottleService.ListForSaleAsync` — fan-out to all followers |
| `WishListMatch` | `BottleService.ListForSaleAsync` — fan-out to wish list owners whose criteria match the listed bottle |
| `OfferReceived` | `OfferService.CreateAsync` — sent to the seller |
| `OfferAccepted` | `OfferService.AcceptAsync` — sent to the buyer, who is asked to confirm when the bottle arrives (#130) |
| `OfferDeclined` | `OfferService.DeclineAsync` — sent to the buyer; also from `AcceptAsync` to the buyers of the other pending offers once no bottle is free (#130) |
| `BottleReviewed` | `BottleReviewService.AddReviewAsync` — sent to the bottle owner (create only, not on update/delete) |
| `BadgeEarned` | `BadgeService.EvaluateAsync` — sent to the badge earner via `CreateSystemAsync` (actor = recipient; `ResourceName` = the `BadgeType` name) |
| `ProductRequestApproved` | `ProductRequestService.ApproveAsync` — sent to the requester (`ResourceId` = new/linked product id, `ResourceName` = product name) |
| `ProductRequestRejected` | `ProductRequestService.RejectAsync` — sent to the requester (`ResourceId` = request id, `ResourceName` = requested product name) |
| `SaleCompleted` | `OfferService.ConfirmReceiptAsync` — sent to the seller when the buyer confirms receiving the bottle (`ResourceId` = offer id, #130) |
| `DealCancelled` | `OfferService.CancelAsync` — sent to the other side of a deal cancelled while it awaited receipt (`ResourceId` = offer id, #130) |
| `DealRated` | `DealRatingService.RateAsync` — sent to the rated collector when the other side rates the deal; names the bottle, never the stars (`ResourceId` = offer id, #128) |
| `AddToBarOffered` | `OfferService.ConfirmReceiptAsync` — sent to the buyer, asking whether to add the bottle to their bar, via `CreateSystemAsync` (actor = recipient; `ResourceId` = offer id, #218) |

## INotificationService methods
- `CreateAsync(recipientId, type, resourceId, resourceName, cancellationToken)` — single recipient; decorator skips if
  `recipientId == currentUser.UserId` (no self-notifications).
- `CreateBulkAsync(recipientIds, type, resourceId, resourceName, cancellationToken)` — fan-out; queries actor display
  name once, `AddRange` + single `SaveChangesAsync`. Decorator filters out self from the list.
- `CreateSystemAsync(recipientId, type, resourceId, resourceName, cancellationToken)` — system notification with **no
  self-skip**:
  - the recipient MAY equal the current user (own-milestone notifications);
  - inner sets `ActorId = recipientId` + the recipient's **own** display name (missing recipient → silent return);
  - used by the badge engine (`BadgeEarned`) and by `OfferService.ConfirmReceiptAsync` (`AddToBarOffered`, #218),
    where the buyer acts and is also the recipient;
  - do NOT "fix" the self-skip on the other two — it protects every other type.
- All three are fire-and-forget calls from trigger services (not controller-exposed). They return `Task` (not
  `Result<T>`).

## API endpoints
- `GET /api/notifications` — returns last 30 + global unread count.
- `POST /api/notifications/{id}/read` and `POST /api/notifications/read-all`.

## Related rules
The triggers in the table live in each feature's services:
- `.claude/rules/domain/bottles.md`: likes, comments, new bottles, listings;
- `.claude/rules/domain/follows.md`, `.claude/rules/domain/messages.md`, `.claude/rules/domain/offers.md`, `.claude/rules/domain/reviews.md`,
  `.claude/rules/domain/deal-ratings.md`;
- `.claude/rules/domain/wish-list.md` (matching), `.claude/rules/domain/badges.md` (`BadgeEarned`), `.claude/rules/domain/catalog.md`
  (product requests).

The bell in the frontend: `.claude/rules/frontend/shared-components.md`.
