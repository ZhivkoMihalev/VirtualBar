---
paths:
  - "**/*Bottle*"
  - "**/*bottle*"
  - "**/BarShelf*"
  - "**/DashboardPage*"
  - "**/MarketplacePage*"
  - "**/PublicBarPage*"
---

# Bottles

## Bottle
| Property | Type | Notes |
|---|---|---|
| `UserId` | `Guid` | FK → AppUser (owner) |
| `Name` | `string` | |
| `DistilleryId` | `Guid?` | FK → Distillery (nullable; soft-delete aware in MapToDto) |
| `Region`, `Country` | `string?` | |
| `Category` | `SpiritCategory` | Whisky/Rum/Cognac/Vodka/Gin/Tequila/Brandy/Other |
| `Age` | `int?` | Age statement in years |
| `VintageYear` | `int?` | Year of distillation |
| `AbvPercent` | `double?` | Alcohol by volume |
| `VolumeMl` | `int?` | Bottle volume |
| `Condition` | `BottleCondition` | Sealed/Opened/Empty |
| `Quantity` | `int` | How many identical bottles this entry stands for — see below |
| `ForSaleQuantity` | `int` | How many of the owned bottles are actually on offer — see below |
| `ReservedQuantity` | `int` | How many of the owned bottles are reserved for buyers until they confirm receipt (#130) — see below |
| `Description` | `string?` | |
| `IsLimited` | `bool` | Limited edition flag |
| `IsForSale` | `bool` | Listed in marketplace |
| `AskingPrice` | `decimal?` | `decimal(18,2)` |
| `Currency` | `string?` | `EUR`, `GBP` or `USD`, stored upper-case (`.claude/rules/domain/currencies.md`) |
| `ForSaleAt` | `DateTime?` | When the bottle was listed for sale (set by `ListForSaleAsync`, cleared by `UnlistFromSaleAsync`) |
| `Barcode` | `string?` | The EAN/UPC on the bottle, 8–14 digits; `nvarchar(14)`, indexed — see below |
| `ProductId` | `Guid?` | FK → Product (nullable) — catalog link; see below |
| `DisplayOrder` | `int` | The bottle's place on its owner's shelf — see below |
| `AcquiredFromOfferId` | `Guid?` | FK → Offer (`Restrict`, indexed): the completed deal the bottle came from (#130) |
| `AcquiredFromAuctionDealId` | `Guid?` | FK → AuctionDeal (`Restrict`): the auction deal the bottle came from (#215) — see below |

### Quantity
- Default `1` (a store default backfills old rows), validated 1 to `BottleLimits.MaxQuantity` (99) in the decorator.
- A bought bottle the buyer adds to their bar joins their entry of the same bottle, `Quantity` + its bottles, only
  while the entry stays within that limit (#220, `.claude/rules/domain/offers.md`).
- One entry = the whole stack, so likes/comments/reviews stay aggregated on it.
- **Every total counts physical bottles:** `BadgeCountKind.Bottles`/`LimitedBottles` sum it,
  `UserProfileService.BottleCount` sums it, and Collection Value multiplies the per-bottle estimate by it.
- Set on add; the owner can adjust it from the bottle detail panel (a quantity-only `PUT` must still echo every other
  field).
- **Never below `ForSaleQuantity`:** `UpdateBottleAsync`'s decorator returns `409` rather than leaving the marketplace
  offering bottles the owner no longer has.
- **Nor below `ForSaleQuantity` + `ReservedQuantity`:** a reserved bottle leaves the entry when its buyer confirms
  receipt, so it must still be there (`409`).

### ReservedQuantity (#130)
- An accepted offer reserves one bottle of the entry until the buyer confirms receiving it or the deal is cancelled
  (`.claude/rules/domain/offers.md`); the free bottles are `Quantity - ReservedQuantity`.
- Set only by `OfferService` with conditional updates on the bottle row (accept `+ 1`, confirm and cancel `- 1`).
  Confirming also takes the bottle out (`Quantity - 1`) and soft-deletes the entry with its last bottle.
- Those updates live in two helpers that auctions share (#215, `.claude/rules/domain/auctions.md`):
  - `BottleReservations`: reserves or frees n bottles of an entry; reserved bottles come off sale first;
  - `BottleTransfer`: takes n reserved bottles out of the seller's entry and gives the buyer a copy, then its image;
    when the buyer adds it, puts the copy into their bar (`AddToBuyersBarAsync`: joins the entry of the same bottle, or
    restores the copy, #220).
  - `BottleReservationsTests` and `BottleTransferTests` cover more than one bottle at a time.
- A reserved bottle is neither for sale nor removable: listing offers only the free bottles, and removing an entry with
  one reserved answers `409`.
- `BottleDto` returns it; the owner's panel says how many are reserved (`bottle.quantityReserved_one`/`_other`).

### AcquiredFromOfferId (#130)
- Set on the buyer's copy of a bottle when they confirm a deal; never by a client.
- The copy is saved soft-deleted and restored when the buyer adds it to their bar (#218,
  `.claude/rules/domain/offers.md`); `OfferService.AddToBarAsync` finds it by this column.
- When the buyer already has the same bottle, the copy joins that entry and stays hidden (#220): the entry keeps its
  own `AcquiredFromOfferId` (none for a bottle added by hand), so this purchase gives it no "Купена от".
- `BottleDto` returns the seller as `AcquiredFromUserId` / `AcquiredFromDisplayName` (null for a bottle added by hand);
  the bottle panel shows "Купена от <seller>" with a link to their bar. A visitor gets neither (see What a visitor does
  not see below).

### AcquiredFromAuctionDealId (#215)
- The same for a lot won at an auction: set on each of the buyer's copies when they confirm receipt, saved hidden, and
  found by this column when they add the lot to their bar (`AuctionDealService.AddToBarAsync`); a copy that joins an
  entry of theirs stays hidden.
- `BottleDto.AcquiredFromUserId` / `AcquiredFromDisplayName` name the auction's seller too, the offer's seller first.

### AuctionId (#215)
- `BottleDto.AuctionId`: the running auction whose lot holds bottles of this entry, for everyone, visitors included,
  since auctions are public; null when none does. An entry in two running auctions names one of them.
- Filled on the bar (`GET /api/bottles?userId=`), on one bottle and on the marketplace (`BottleService.WithAuctionsAsync`).
- The bottles of a running auction are reserved, so they are off sale and cannot be removed (see ReservedQuantity).
- The bar marks such an entry with a gavel on its bottle (`BarShelf`, "На аукцион", `bottle.onAuction`), and the bottle
  panel shows "На аукцион" as a link to the auction. The panel offers its owner "Пусни на аукцион" while a bottle of the
  entry is free (`.claude/rules/domain/auctions.md`).

### ForSaleQuantity
- A stack can be listed **in part**.
- Invariant maintained by the service, not the DB:
  - `ListForSaleAsync` sets it to `request.Quantity` (validated 1..`Quantity - ReservedQuantity` in the decorator;
    omitted → **1**, so an older client lists a single bottle rather than the whole stack);
  - accepting an offer lowers it by one, and unlists the entry when the last listed bottle is reserved (#130);
  - `UnlistFromSaleAsync` zeroes it.
- Only meaningful alongside `IsForSale`, which stays the authoritative listed/not-listed flag every query filters on.
- `BadgeCountKind.ActiveListings` sums **this**, not `Quantity`; the Dashboard "for sale" stat and the marketplace `×N`
  badge read it too.
- `AskingPrice` stays **per bottle** — the UI labels it so once more than one is offered.
- Changing the offered count means unlist + re-list (the already-for-sale `409` guard still blocks a silent re-list).

### ProductId
- Set by explicit pick or exact-`CanonicalKey` auto-link in `AddBottleAsync`.
- `UpdateBottleAsync` assigns it blindly from the request (null = unlink — clients must echo the current value).
- The bottle's own fields remain the display truth.
- An admin's merge of a duplicate product moves its live bottles to the product that stays, their own fields unchanged
  (#126, `.claude/rules/domain/catalog.md`, Admin corrections).
- On add, a bottle linked to a vintage-dated product (explicit pick or auto-link) takes the product's `VintageYear` when
  the request gives none; a different year from the collector is kept (#59).
  - The add form shows a warning then (`VintageMismatch`), offering the matching vintage of the line or
    "Request vintage <year>", which unlinks the bottle and renames it so saving files the request.
  - In the add form a product fills the field with its vintage. The next product without one clears a vintage the form
    filled (from a product or a barcode's suggestion) and keeps one the collector typed.

### Barcode (#49)
- Set on add and assigned on update from the request (`AddBottleRequest`/`UpdateBottleRequest.Barcode`), trimmed, blank
  → null (`BarcodeFormat.Normalize`); `BottleDto` returns it.
- Update assigns it like every other field: null clears it, so a client echoes the current value (the bottle panel's
  quantity change does).
- Not 8–14 digits → `400` from `BottleValidationDecorator` (`BarcodeFormat.IsValid`). The add form therefore sends only
  a valid one (`toBarcode` in `src/lib/barcode.ts`): a mistyped barcode never blocks adding the bottle.
- A linked bottle with a barcode records it for its product (`ProductBarcode`, `.claude/rules/domain/catalog.md`), and
  an unlinked one's product request carries it.
- Pricing uses it when the bottle's product has none (`.claude/rules/domain/pricing.md`).
- **The add form** (`DashboardPage`): a barcode typed or scanned (`BarcodeScannerDialog`) is looked up at once.
  - A product (`Catalog` or `Collectors`) fills every field from it, like a catalog pick, and links it (#120); the link
    is a barcode link, so editing the name keeps it, while changing the barcode or a later miss drops it. For
    `Collectors` the message says how many collectors back it (`addBottle.barcodeFromCollectors`).
  - A suggestion (`Bottles`) fills the fields from other collectors' bottles, links nothing, and sends its country and
    region with the bottle (`addBottle.barcodeSuggested`): saving files a product request, as for any unknown bottle.
  - A miss (`404`) asks to pick the bottle from the catalog (`addBottle.barcodeNotFound`); the barcode stays in the
    field and is saved with the picked product, which records it (`ProductBarcode`). `400` and other failures have
    their own messages.
- **The bottle panel** (`BarcodeSection`, owner only): the owner types or scans the barcode of a bottle already added,
  which is the only way an older bottle gets one; an empty field clears it.

### DisplayOrder
- A user's bottles are listed in this order.
- `PUT /api/bottles/reorder` sets it from the order of ids the owner sends; it sees only the caller's own bottles, so
  another collector's id answers `404`.

### Relations and computed fields
- One `Bottle` → many `BottleImage`, `BottleLike`, `BottleComment`, `BottleReview`.
- `BottleDto` additionally carries `AverageScore` (1 decimal, null when no reviews) + `ReviewsCount` — **computed in
  queries, never denormalized** (projected the same way `LikesCount`/`CommentsCount` are in `BottleService`).
- `BottleDto.ProductBrand` is the brand of the bottle's non-deleted catalog product, falling back to the product's
  non-deleted distillery, or null. The three reads (a bar, one bottle, the marketplace) fill it; the answers to adding
  and editing a bottle do not. The marketplace card (#205) and the form that starts an auction (#259) name the bottle
  with it.

### What a visitor does not see
- `GET /api/bottles?userId=` and `GET /api/bottles/{id}` stay `[AllowAnonymous]` (public bars), but for a caller who is
  not logged in `BottleService.ForViewer` sets to null what is for logged-in collectors only:
  - `AskingPrice` and `Currency`, like the marketplace (#103);
  - `AcquiredFromUserId` and `AcquiredFromDisplayName`, so nobody without an account reads who bought from whom (#261).
    Any logged-in collector sees them, on anyone's bar.
- A visitor still gets `IsForSale` and `ForSaleQuantity`: the owner decided a visitor may see **that** a bottle is for
  sale, only not its price.
- The other endpoints that return a price need no such step: the marketplace is `[Authorize]`, the home feed sends
  for-sale items only to a logged-in user, and the product page sends a visitor no listings (`.claude/rules/domain/catalog.md`).

## API endpoints (`/api/bottles`)
`BottlesController` is `[Authorize]`, except the two public-bar reads. Every refusal below comes from
`BottleValidationDecorator`; a change to another collector's bottle answers `403` (pinned in `OwnershipTests`).
- `GET /api/bottles?userId=` — `[AllowAnonymous]`; a collector's bar: the non-deleted bottles by `DisplayOrder`, then
  newest. `400` empty `userId`. A visitor gets no price and no seller (see above).
- `GET /api/bottles/{id}` — `[AllowAnonymous]`; one bottle. `404` missing or deleted. A visitor gets no price and no seller.
- `GET /api/bottles/marketplace?search=&category=&sort=` — `[Authorize]` (#100); every listed bottle (`MarketplaceQuery`).
  - Each bottle carries `OwnerRating`, its owner's shown deal ratings in short, or null (#128,
    `.claude/rules/domain/deal-ratings.md`); no other bottle endpoint fills it.
  - The card titles the bottle with its `ProductBrand`, "Lagavulin · 16 Year Old", once (#205, `withBrand` in
    `src/lib/productName.ts`).
  - `search` (trimmed, blank = none) matches the bottle name or its distillery's name; `category` filters.
  - `sort` is `price_asc`, `price_desc` or `newest`; any other value, or none, is `newest` (`CreatedAt` ↓).
- `POST /api/bottles` — add (`AddBottleRequest`) → `201` with the bottle.
  - `400` blank name, quantity outside 1–99, a barcode that is not 8–14 digits, or an unknown or deleted product
    (`Selected product does not exist.`).
  - `404` unknown or deleted distillery.
- `PUT /api/bottles/{id}` — update (`UpdateBottleRequest`, every field echoed, see ProductId above).
  - `400` blank name, quantity outside 1–99, a barcode that is not 8–14 digits, or an unknown product; `404` missing
    bottle or unknown distillery; `403` another collector's.
  - `409` a quantity below `ForSaleQuantity`, or below `ForSaleQuantity` + `ReservedQuantity`.
- `POST /api/bottles/{id}/list-for-sale` — list (`ListForSaleRequest`: price, currency, quantity).
  - `404` missing; `403` another collector's; `409` already listed, or every bottle reserved for buyers.
  - `409` `{ error, reason: "PhotoRequired" }` for a bottle without a live image (#237, see Photos of a sale below).
  - `400` a quantity outside 1..the free bottles (`Quantity - ReservedQuantity`), or an unsupported currency
    (`.claude/rules/domain/currencies.md`).
- `POST /api/bottles/{id}/unlist` — `404` missing; `403` another collector's; `400` not listed.
- `PUT /api/bottles/reorder` — set `DisplayOrder` from the ids sent (`ReorderBottlesRequest`).
  - `400` no ids or duplicate ids; `404` any id that is not one of the caller's own bottles.
  - The caller's bottles missing from the request keep their relative order after the ones sent.
- `DELETE /api/bottles/{id}` — soft delete. `404` missing; `403` another collector's; `409` a bottle of it is reserved
  for a buyer.

## BottleImage
| Property | Type | Notes |
|---|---|---|
| `BottleId` | `Guid` | FK → Bottle |
| `Url` | `string` | An upload under `/uploads/bottles/`, or a catalog product's `ImageUrl` — see below |
| `IsPrimary` | `bool` | Cover image |
| `SortOrder` | `int` | Gallery order |

### Image endpoints (`BottleImagesController`)
`[Authorize]`. Every refusal comes from `BottleImageValidationDecorator`; another collector's bottle answers `403`
(pinned in `OwnershipTests`). An image is the bottle's cover (`IsPrimary`) when the bottle has no other live image, and
goes last in the gallery (`SortOrder`).
- `POST /api/bottles/{bottleId}/images` — upload, multipart `file`: JPEG, PNG or WebP (`ImageUploadTypes`), at most
  10 MB; saved as `/uploads/bottles/<guid><ext>`, the extension taken from the checked content type.
  - `400` no file, another type, over 10 MB; `404` missing bottle.
- `POST /api/bottles/{bottleId}/images/link` — gives the bottle the image of a catalog product
  (`LinkImageRequest.ProductId`). The service stores that product's `ImageUrl`: the request carries no address, so a
  collector cannot make the bottle's viewers load one (#131).
  - `400` no `productId` (an old `{ url }` body included) or a product without an image; `404` missing bottle, or an
    unknown or deleted product.
  - The add form calls it after saving a bottle linked to a product with an image, unless the collector uploaded a
    photo (`DashboardPage`, `linkBottleImage`).
- `DELETE /api/bottles/{bottleId}/images/{imageId}` — soft delete; `404` an image of another bottle, even one the
  caller owns (#72). The bottle panel's photos call it (#237).
  - `409` `{ error, reason: "PhotoRequired" }` for the last live image of a bottle for sale (`IsForSale`) or in a
    running auction's lot (#237).
  - Deleting the cover makes the bottle's next live image the cover, by `SortOrder`, then `CreatedAt` (#236): the feed
    shows only a primary image.
  - The file goes too, but only when the `Url` names a file inside the bottle uploads folder
    (`BottleUploads.FilePathOf`) and no other live image and no catalog product, deleted or not, has the same `Url`
    (#134). A bottle linked from the catalog, or the product itself, can show the very same upload.
  - `BottleUploads.FilePathOf` goes through `UploadFolder.FilePathOf`, which the distillery photos use too
    (`.claude/rules/domain/distilleries.md`).
- **Data fix (#131, approved by the owner):** the migration `HideBottleImagesWithArbitraryUrls` soft-deletes every live
  image whose `Url` is neither a file straight under `/uploads/bottles/` nor a product's `ImageUrl`. Where it hid a
  cover, the bottle's next remaining image becomes the cover, since the feed shows only a primary image.
  `BottleImageCleanupTests` runs its SQL on SQL Server.

### Photos of a sale (#237)
- A bottle needs a photo to be sold: listing it (`BottleValidationDecorator`) and starting an auction with it
  (`AuctionValidationDecorator`, `.claude/rules/domain/auctions.md`) answer `409` with the reason
  `BottleErrorReasons.PhotoRequired` while it has no live image.
- Any live image counts, the catalog product's image linked when the bottle was added included.
- The last photo of a bottle for sale or on auction cannot be removed (the `DELETE` above). Listings and auctions
  started before #237 keep going without one.
- **The bottle panel** (`PhotosSection`, owner only): the photos, the cover first, each opening full size
  (`PhotoLightbox`) and removable after a question; "Добави снимки" uploads several, one request each, and refuses a
  file that is not JPEG, PNG or WebP of at most 10 MB before sending it (`arePhotos` in `src/lib/bottlePhotos.ts`).
  - Without a photo the sale shows "Добави снимка…" (`bottle.photoRequiredToSell`) instead of its form, and
    "Пусни на аукцион" is disabled with `bottle.photoRequiredToAuction` under it.
  - On a bottle for sale or on auction with one photo left, the section says it stays (`bottle.keepLastPhoto`).

## BottleLike
Composite PK: `(BottleId, UserId)`. No `BaseEntity`.
| Property | Type |
|---|---|
| `BottleId` | `Guid` |
| `UserId` | `Guid` |
| `LikedAt` | `DateTime` |

## BottleComment
| Property | Type | Notes |
|---|---|---|
| `BottleId` | `Guid` | FK → Bottle |
| `UserId` | `Guid` | FK → AppUser (author) |
| `Content` | `string` | |

## Related rules
Bottle code also does work that other rule files describe:
- `BottleService.GetMarketplaceAsync` gives each listing its owner's deal ratings in short
  (`.claude/rules/domain/deal-ratings.md`).
- `BottleService.AddBottleAsync` links the bottle to the catalog (`.claude/rules/domain/catalog.md`, Add-bottle resolution
  order), notifies followers (`NewBottleFromFollowing`) and evaluates badges (`BottleAdded`).
- `AddBottleAsync` and `UpdateBottleAsync` record a linked bottle's barcode for its product (`ProductBarcode`,
  `.claude/rules/domain/catalog.md`).
- `BottleService.ListForSaleAsync` notifies followers (`BottleListedForSale`), matches wish lists and notifies their
  owners (`WishListMatch`, `.claude/rules/domain/wish-list.md`) and evaluates badges (`BottleListed`).
- `BottleLikeService.LikeAsync` sends `BottleLiked` and evaluates the owner's badges (`LikeReceived`);
  `BottleCommentService.AddCommentAsync` sends `BottleCommented`.
- `ListForSaleAsync` accepts only the supported currencies (`.claude/rules/domain/currencies.md`).
- A deal reserves a bottle, takes it off sale, takes it out of the seller's bar when the buyer confirms receipt, and
  puts it in the buyer's bar when they choose to add it (`.claude/rules/domain/offers.md`); an auction does the same for
  every bottle of its lot (`.claude/rules/domain/auctions.md`).
- `BottleImageService.LinkImageAsync` gives a bottle its catalog product's `ImageUrl` (`.claude/rules/domain/catalog.md`).
- A bottle needs a photo to be listed or auctioned, and keeps its last one while on sale (#237, above); the auction's
  page shows every photo of its lot (`.claude/rules/domain/auctions.md`).
- Notification types: `.claude/rules/domain/notifications.md`. Badges: `.claude/rules/domain/badges.md`. A bottle's price estimate
  and the collection value: `.claude/rules/domain/pricing.md`.
