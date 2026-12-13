---
paths:
  - "**/*Product*"
  - "**/product*"
  - "**/CatalogPage*"
  - "**/catalog*"
  - "**/barcode*"
  - "**/CommunityAggregates*"
---

# Product catalog

## Product
Canonical catalog entry for a spirits product. Not user-owned.

| Property | Type | Notes |
|---|---|---|
| `Name` | `string` | Required |
| `Brand` | `string?` | The name on the label — see below |
| `DistilleryId` | `Guid?` | FK → Distillery (`DeleteBehavior.Restrict`) — **where it was made**, known only for some products (blends like Johnnie Walker have none) |
| `Category` | `SpiritCategory` | |
| `Country`, `Region` | `string?` | |
| `Age` | `int?` | |
| `VintageYear` | `int?` | Year of distillation of a vintage-dated product — see Years below |
| `ReleaseYear` | `int?` | Year of a yearly edition — see Years below |
| `AbvPercent` | `double?` | |
| `VolumeMl` | `int?` | |
| `Barcode` | `string?` | The product's own EAN/UPC (seed or approved request); a barcode lookup tries it first |
| `ImageUrl` | `string?` | Set by an admin (seed rows have none): an upload, or the source bottle's picture at an approval (#126); the only image a bottle can link (#131) |
| `Description` | `string?` | |
| `CanonicalKey` | `string` | `ProductKey.For(distilleryName ?? brand, name, category, age, null, volumeMl)` — **filtered unique index** `WHERE [IsDeleted] = 0` |
| `Origin` | `ProductOrigin` | `Seeded` / `Approved` (append-only enum) |
| `EditedAt` | `DateTime?` | When an admin last edited its fields (#126); the seeder leaves an edited product alone |

- **`Brand` is independent of `DistilleryId`, not an alternative to it.** Every seeded row carries one, and it may differ
  from the distillery (Caorunn @ Balmenach, Meikle Toir @ GlenAllachie, The One @ Lakes Distillery). It is nullable
  only because an admin-approved product may omit it; both read paths then fall back to the non-deleted distillery name.
- `ProductKey` normalization is **frozen** (shared with the `PriceSnapshot` cache — changing it would orphan both).

### Years (#59)
- A year in a product's name means one of three things, so a product has **one of two year fields, or neither**:
  - `VintageYear`: the year of distillation or harvest (Frapin Millésime 1988, Velier Enmore 1988, Macallan 81 Year Old
    1940). It is the bottle's kind of year: a bottle linked to the product takes it as its own `VintageYear`.
  - `ReleaseYear`: the year of a yearly edition (Lagavulin 12 Year Old Special Release 2021, Macallan Classic Cut 2020
    Edition, Midleton Very Rare Vintage Release 2019). It links a series, but is never copied to a bottle.
  - neither: the year is part of the name (Angostura 1824, Macallan "The 1824 Series", Replica 1841, Travel Series
    1920s, Brora Triptych 1972 1977 1982), and every product with no year in its name.
- Never both: the check constraint `CK_Products_OneYearKind`.
- Each vintage stays its own product with the year in the name, as the seed always had it, so prices, reviews and owners
  are per vintage through the `CanonicalKey`, which does not change. Vintage is a property of specific products, never
  of a category: no vodka carries a year (`ProductSeedDataTests.NoVodkaSeedRow_CarriesAYear`).
- **The line** of a dated product: the live products with the same category, the same maker (the same `DistilleryId`,
  or with no distillery the same `Brand`), the same kind of year, and the same name without the year
  (`ProductYearLine.Of`, case and spacing ignored). It is computed on read, never stored; the product page lists it as
  `OtherYears`.
- The 285 seeded names with a year were classified by hand and approved by the owner (2026-11-06): 93 vintages, 150
  editions, 42 without a year. The list is the seed files themselves.

### Seeding
- The catalog is **hand-curated**, not generated. There was an offline import CLI (`tools/ProductImport`, slice 08); it
  was removed because it never produced a single shipped row and re-running it would have destroyed the curated files.
  The invariants it used to check on demand now run on every build in `ProductSeedDataTests` — see
  `docs/features/product-catalog/08-data-import-pipeline.md`.
- Seeded on startup by `ProductSeeder` with **top-up semantics** (the `DistillerySeeder` pattern).
- One embedded seed file **per category** — `SeedData/products.<category>.seed.json` (`whisky`, `rum`, `cognac`,
  `brandy`, `vodka`, `gin`, `tequila`, `other`). User-curated and growing — ~3400 rows; no fabricated data — unknown
  fields are null.
- The csproj embeds them with the glob `Persistence\SeedData\products.*.seed.json`, and `SeedProductsAsync` reads every
  matching manifest resource in ordinal order, so adding a new category file needs no code change. Each row still
  carries its own `category` field.
- It inserts only rows whose `CanonicalKey` is not yet present and never re-inserts existing rows (soft-deleted
  included, so a merged duplicate never comes back).
  - A key an admin edit retired counts as present too (`ProductRetiredKeys`, #126): the original row of a corrected
    product is never inserted again as a duplicate of it.
- **The one update (#59, approved by the owner):** a seed row may carry `vintageYear` or `releaseYear`, and an existing
  live product with neither year gets that year and nothing else (`ProductSeeder.FillYearsAsync`). Rows seeded before the
  years existed would otherwise never get one. A product that already has a year, or is soft-deleted, is left as it is,
  so a later change of a year in a seed file does not reach an existing product.
  - So is a product an admin edited (`EditedAt` set, #126): a year the admin removed never comes back.
- `ProductSeedDataTests.EverySeedYear_IsAYearTheNameShows_AndOnlyOneKindIsSet` pins that a seeded year is one of the
  years in the name (1800 to next year), never both kinds.
- Rows with unparseable categories are skipped, in-file duplicate keys collapse to the first, and distillery names
  resolve case-insensitively (miss → `Brand` fallback + null FK).
- That fallback is a **silent data loss**: the row keeps its name but loses the FK, so it disappears from
  `/api/distilleries`, the add-bottle picker and wish-list matching. It is therefore both:
  - **logged**: `SeedProductsAsync` takes an optional `ILogger` and warns with the offending names;
  - **enforced**: `ProductSeedDataTests.EverySeedDistillery_ExistsInDistillerySeeder` fails the build when a seed file
    names a distillery `DistillerySeeder` does not know.
- When that test fires, either add the name to `DistillerySeeder` (a real production site) or move it to `brand` (a
  range or label — e.g. Port Charlotte is a Bruichladdich line, not a distillery).
- `ProductSeedDataTests.EverySeedRow_CarriesABrand` additionally pins that every row names its label brand.
- Tests assert seed invariants, never an exact row count.

### Add-bottle resolution order (`BottleService.AddBottleAsync`)
1. Explicit `ProductId` from the client (decorator validates existence) → link.
2. Else exact `CanonicalKey` match → **auto-link silently**.
3. Else auto-file a `ProductRequest` with `SourceBottleId` — wrapped `try/catch → LogError`, non-success `Result`
   ignored (the badge-engine philosophy: a request bug never fails adding a bottle).
   - The request carries the bottle's `Barcode`, so the approved product gets it (#49).
- A bottle linked by 1 or 2 with a `Barcode` records that barcode for its product (`ProductBarcode`, see Barcodes below);
  so does an update of a linked bottle (`BottleService.RecordBarcodeAsync`) and an approval that links it (see
  ProductRequest → Design).

### Barcodes (#49)
- The platform builds its own barcode database: the catalog has no barcodes yet (no seed row carries one), so they come
  from collectors.
- A barcode is 8 to 14 ASCII digits once trimmed (`BarcodeFormat`: EAN-8, UPC-A, EAN-13, ITF-14), for bottles,
  product requests and the lookup alike.
- **One number, several forms:** a GTIN keeps its value with zeros added in front, so the UPC-A 082184090466 is also
  the EAN-13 0082184090466 and the GTIN-14 00082184090466. `BarcodeFormat.Equivalents` gives every form (the barcode as
  given, then 8, 12, 13 and 14 digits where they fit); the lookup, the pair check and the admin list match on all of
  them. Barcodes are stored as given, never rewritten.
- `ProductLookupService.LookupByBarcodeAsync` answers from the platform's own data only, as a `BarcodeLookupDto`
  (`Source`, `Product` or `Suggestion`, `Collectors`):
  1. `Catalog`: a non-deleted product whose own `Barcode` matches, `OrderBy(CreatedAt).ThenBy(Id)` (oldest wins);
     `Collectors` is 0.
  2. `Collectors`: else the products collectors gave the barcode (live `ProductBarcode` rows of a live product). The one
     most collectors back wins (the distinct collectors who recorded the pair or whose live linked bottles carry the
     barcode), then the oldest pair; `Collectors` is that count. A product with a removed pair is ruled out, whatever
     the bottles say.
  3. `Bottles`: else the live bottles with the barcode that are not linked (products waiting for an admin): a
     `BarcodeSuggestionDto` with, per field, the value most of them carry (blank text ignored, a deleted distillery
     ignored), a tie going to the most recent bottle's; `Collectors` is their distinct owners. It has no id: nothing
     is linked.
  - Neither → `NotFound`.
  - A product is returned whole as a `ProductDto`, the shape of the catalog search (#120): the add form fills it
    exactly like a pick. Search and lookup project through the one `ProductMapping.ToDto`, so they cannot disagree
    about a product (`Brand` falls back to the non-deleted distillery name in both).
- There is **no external barcode database**: the UPCitemdb lookup was removed (owner, 2026-11-08) because its data
  could not fill the add form. Its settings section and its image download went with it.
- `ProductValidationDecorator`: blank → `Fail("Barcode is required.")`, not 8–14 digits → `Fail`, then the barcode is
  trimmed once; a swallowed exception is logged and answers `Fail`.
- One product can have several barcodes (with or without a gift box, other markets, a new label); a collector's pick
  after a missed lookup is how the platform learns one.

### API endpoints (`/api/products`)
- `GET /api/products?search=&category=&limit=` — `[AllowAnonymous]` catalog search.
  - `search` trimmed, min 2 chars, max 100.
  - `limit` clamped 1–**51** (default 20). The cap is deliberately one over the 50 a client renders, so asking for 51
    and getting 51 back proves there are more matches without a count query; `ProductSelect` uses exactly that to
    decide whether to show its "refine your search" hint.
  - Matches `Name`/`Brand`/`Distillery.Name` (contains; case-insensitivity comes from the SQL Server collation, not the
    code); starts-with ranked first.
  - It projects through `ProductMapping.ToDto`, as the barcode endpoint does, so both paths agree on the same product.
- `GET /api/products/barcode/{barcode}` — `[Authorize]`; the catalog, the collectors, then their bottles (see
  Barcodes) → `BarcodeLookupDto`. `400` blank or not 8–14 digits, or a failed lookup; `404` nobody has it.
- `GET /api/products/browse?search=&category=&distilleryId=&sort=&page=&pageSize=` — `[AllowAnonymous]`; the public
  `/catalog` and the distillery page → `PagedResult<ProductCardDto> { Items, HasMore }`.
  - `search` is optional: omitted/blank lists the whole catalog; a term filters exactly like the search endpoint,
    2–100 chars.
  - `distilleryId` (#129) keeps only that distillery's products (`Product.DistilleryId`), in every order; an unknown or
    deleted distillery → `404` (`ProductCatalogValidationDecorator`, checked after the term, sort and page guards).
  - `sort` (added in #56) takes a `ProductSort` member by name, one of the six in the table below.
  - Omitted, it is name order without a term and relevance with one; relevance without a term falls back to name
    order. An explicit `sort` replaces the relevance order; the filter is unchanged.
  - An undefined value → `400` (`ProductCatalogValidationDecorator`; an unknown name already fails model binding).

    | Value | Order |
    |---|---|
    | `Name` | name A–Z |
    | `Relevance` | name starts with the term first, then name |
    | `TopRated` | 3+ reviews first, then 1–2, then none; within each, average score ↓, then review count ↓ |
    | `MostReviewed` | review count ↓ |
    | `Popular` | distinct owners ↓ |
    | `ForSale` | current listings ↓ |
  - Every order ends with `Name, Id`, so paging never repeats or skips a product.
  - `TopRated`'s threshold (`MinReviewsToRankFirst`, 3) keeps one 100/100 review below a product with many reviews
    averaging 95; the card still shows the plain average. The owner chose it over a weighted (Bayesian) score, whose
    order would contradict the averages on the cards.
  - `page` ≥ 1 (≤ 1000, beyond → `400`); `pageSize` clamped 1–48 (default 24).
  - Each card adds `OwnersCount` (distinct users), `ReviewsCount`, `AverageScore` and `ListingsCount` over the
    product's non-deleted linked bottles. The query computes them once and both orders and returns them, so the order
    and the card cannot disagree.
  - The review count and average come from one grouped pass over the live reviews, left-joined to the products. A
    review subquery per product made `TopRated` take about 2.5 s over the ~3400 products; the join takes about 60 ms
    (local SQL Server, every order).
- `GET /api/products/{id}` — `[AllowAnonymous]`; the `/product/:id` page → `ProductDetailDto`.
  - The product (+ `Description`) plus, over every non-deleted linked bottle:
    - the review aggregate (`AverageScore`, `ReviewsCount`, top-3 `TopFlavors` with the same tie-break as a bottle);
    - `OwnersCount` + the top 20 `Owners` ranked by physical bottles (`Sum(Quantity)`);
    - the top flavors and owners come from `CommunityAggregates`, which the distillery page shares
      (`.claude/rules/domain/distilleries.md`);
    - `ListingsCount` (the same count as the catalog card's) for everyone, and every for-sale `Listings` entry
      (newest first) **only for a logged-in caller**: a visitor gets `listings: []`, since the listings (seller, price)
      are for collectors, like the marketplace (#102). `ProductCatalogService` branches on `ICurrentUser.IsAuthenticated`
      (viewer-dependent content, like `FeedService`; not a validation, so it is not in the decorator). Each listing
      carries `SellerRating`, the seller's shown deal ratings in short, or null (#128,
      `.claude/rules/domain/deal-ratings.md`);
    - the 5 `LatestReviews`;
    - `VintageYear`, `ReleaseYear` and `OtherYears`: the other products of a dated product's line (see Years), oldest
      first, each as a `ProductYearDto` with its year, average score and listings count; empty for an undated product.
    - `Auctions`: the running auctions with a bottle of the product in their lot, the soonest to end first, at most
      `ProductCatalogService.ProductAuctionsLimit` (10), as `AuctionCardDto`, for everyone: auctions are public (#215,
      `AuctionQueries.ForProductAsync`).
  - `404` unknown/deleted product.
- `GET /api/products/{id}/reviews?page=&pageSize=` — `[AllowAnonymous]`; the rest of the product's reviews, newest
  first → `PagedResult<BottleReviewDto>`; `pageSize` clamped 1–50 (default 10); `404` unknown/deleted product.

- The admin's corrections (edit, image, merge) are under `/api/products` too: see Admin corrections below.

All three are **computed on read** (no stored aggregates, no migration) and use `pageSize + 1` for `HasMore` instead of
a count query. Reviews on the product page are mapped through the same `ReviewMapping.ToDto` as the bottle reviews, so
the two cannot drift.

## ProductBarcode
A barcode a collector gave a catalog product (#49): they saved a bottle with that barcode linked to that product.

| Property | Type | Notes |
|---|---|---|
| `ProductId` | `Guid` | FK → Product (`Restrict`) |
| `Barcode` | `string` | 8–14 digits, trimmed; `nvarchar(14)` |
| `AddedByUserId` | `Guid` | FK → AppUser (`Restrict`) — the collector who first linked the pair |

- Recorded by `ProductBarcodeRecorder.RecordAsync` whenever a bottle with a `Barcode` gets a `ProductId`: added or
  updated (`BottleService`), or linked by an approval (`ProductRequestService`), with the bottle's owner as
  `AddedByUserId`. It is added to the context only, so it is saved with the bottle in one transaction.
- Skipped when the pair is known in any form of the barcode: a row already saved, one waiting in the same save, or a
  **removed** one. A removed pair is an admin's decision that the barcode is not this product, so it never comes back.
- Index `(Barcode, ProductId)`, **not unique**: two collectors linking the same new pair at once both get a row, which
  the lookup tolerates; a unique index would fail one of the two bottle saves.
- Never removed with the bottle: a deleted bottle's barcode stays known. Only an admin removes a pair (soft delete).

### Admin (`ProductBarcodeService`, `ProductBarcodeValidationDecorator`)
- The list: live pairs of live products, newest first, optionally matching a part of the barcode or of the product's
  name or brand. Each row carries the product (brand falling back to the live distillery), who added it, `Collectors`
  (as the lookup counts them) and `Conflict`: the barcode, in any form, also belongs to another live product, through a
  pair or as that product's own.
- Removing a pair soft-deletes every live row of that product in every form of its barcode.

### API endpoints (`/api/product-barcodes`, `[Authorize]`, admin only)
- `GET /api/product-barcodes?search=&page=&pageSize=` → `PagedResult<ProductBarcodeDto>`.
  - `search` trimmed, blank = all, at most 100 chars (`400` beyond); `page` ≥ 1 (≤ 1000, beyond → `400`); `pageSize`
    clamped 1–50 (default 30).
- `DELETE /api/product-barcodes/{id}` → `204`; `404` no live pair has the id.
- Both `403` for a collector who is not an admin.

## Admin corrections (#126)
An admin edits a product, its image, and merges a duplicate into the product that stays (`ProductAdminService` behind
`ProductAdminValidationDecorator`). The owner approved the design on 2026-11-29; the issue records it.

### ProductRetiredKey
A canonical key a product had before an edit changed it. `BaseEntity`; index `(ProductId, CanonicalKey)`.
| Property | Type | Notes |
|---|---|---|
| `ProductId` | `Guid` | FK → Product (`Restrict`) |
| `CanonicalKey` | `string` | `nvarchar(450)`, as `Product.CanonicalKey` |

- Only the seeder reads it (see Seeding). It never links a bottle: the old fields may have been a real mistake, not
  another spelling of the product.

### Edit
- `UpdateAsync` replaces every editable field (`UpdateProductRequest`): `Name`, `Brand`, `DistilleryId`, `Category`,
  `Country`, `Region`, `Age`, `VintageYear`, `ReleaseYear`, `AbvPercent`, `VolumeMl`, `Barcode`, `Description`.
  - The decorator trims every text and makes a blank one null. Bounds (`ProductEditLimits`): name required and ≤ 200,
    brand ≤ 200, country and region ≤ 100, description ≤ 4,000; age 1–100, ABV 1–96, volume 20–6000; barcode 8–14
    digits; the years through `ProductYears.Problem`; a defined `Category`; a live distillery (`400` otherwise).
  - `CanonicalKey` is recomputed with the live distillery's name, else the brand. A changed key retires the old one
    (once per product and key).
  - Another live product with the new key → `409` with reason `ProductErrorReasons.DuplicateProduct`: the two are one
    bottle, so the admin merges them instead. The decorator checks first; the service maps a lost race on the unique
    index to the same answer.
  - It sets `EditedAt`. Linked bottles keep their own fields; their price key follows the product's new key
    (`.claude/rules/domain/pricing.md`).
- `GetForEditAsync` gives the stored fields as `ProductEditDto`, with `Brand` as stored (no distillery fallback), so the
  form never writes a brand nobody gave.
- No plain delete: a wrong product is merged into the right one.
- Name, distillery and the rest of a bottle's own fields are never changed to match an edited product.

### Image
- `SetImageAsync` saves the upload under `wwwroot/uploads/products/` (JPEG, PNG or WebP through `ImageUploadTypes`,
  ≤ 10 MB, the extension from the checked content type) and makes it the product's `ImageUrl`.
- `RemoveImageAsync` takes it off the product.
- Neither removes the previous file: a bottle that linked the image shows the very same file.
- An approval's explicit `ImageUrl` must be a file straight under `/uploads/bottles/` or `/uploads/products/`
  (`UploadFolder.IsFileUrl`), else `400`; the admin page no longer offers the field (see ProductRequest → Design).

### Merge
`MergeAsync` merges the product in the route (the duplicate) into `MergeProductRequest.TargetProductId`.
- **A dry run by default** (`DryRun = true`): it makes the same changes in memory, throws them away and returns the
  counts (`ProductMergeDto`), so the preview and the merge cannot disagree.
- Otherwise, in one save:
  - the duplicate's live bottles move to the target (their own fields unchanged; reviews and prices follow them);
  - its live barcode pairs move, unless the target knows the barcode in any form (a pair, removed or not, or its own
    barcode): that pair is removed instead. Its own `Barcode` becomes the target's when the target has none, else a
    pair recorded by the admin, unless already known;
  - its live wishes move; a collector who already wishes for the target keeps one wish, the other is removed;
  - approved requests with `ResolvedProductId` of the duplicate point to the target;
  - the duplicate is soft-deleted with its key, so its page answers `404` and the seeder never inserts it again.
- Silent: no notifications. A pair the admin removed from the duplicate stays with it.
- Guards: the target is another live product (`400` otherwise); the duplicate is live (`404`).
- Nothing redirects from a merged product: a bottle typed later with the duplicate's fields files a request, which the
  admin links to the existing product (the owner's decision, 2026-11-29).

### API endpoints (`/api/products`, `ProductAdminController`, `[Authorize]`, admin only)
Every one answers `403` for a collector who is not an admin, then `404` for an unknown or deleted product.
- `GET /api/products/{id}/edit` → `ProductEditDto`.
- `PUT /api/products/{id}` (`UpdateProductRequest`) → the saved `ProductEditDto`; `400` a field out of bounds; `409`
  `DuplicateProduct`.
- `POST /api/products/{id}/image` (multipart `file`) → `ProductEditDto`; `400` no file, another type, over 10 MB.
- `DELETE /api/products/{id}/image` → `ProductEditDto`.
- `POST /api/products/{id}/merge` (`MergeProductRequest`) → `ProductMergeDto`; `400` the target is the same product,
  or unknown or deleted.

## ProductRequest
A user's request to add a missing product to the catalog.

| Property | Type | Notes |
|---|---|---|
| `UserId` | `Guid` | FK → AppUser (requester, `DeleteBehavior.Restrict`) |
| `Name`, `Brand?`, `DistilleryId?`, `Category`, `Age?`, `AbvPercent?`, `VolumeMl?`, `Barcode?`, `Country?`, `Region?` | | Proposed fields mirroring `Product` |
| `VintageYear`, `ReleaseYear` | `int?` | Requested year (#59): at most one, 1800 to next year, shown in the name (`ProductYears.Problem`); check constraint `CK_ProductRequests_OneYearKind` |
| `UserNote` | `string?` | ≤ 500 chars (`Brand` ≤ 200) |
| `CanonicalKey` | `string` | **Filtered unique index** `WHERE [Status] = 0 AND [IsDeleted] = 0` — one pending request per key, globally |
| `Status` | `ProductRequestStatus` | `Pending` / `Approved` / `Rejected` (append-only — withdraw is a soft-delete, no `Withdrawn` member) |
| `AdminNote` | `string?` | |
| `ResolvedProductId` | `Guid?` | FK → Product (`Restrict`) |
| `SourceBottleId` | `Guid?` | FK → Bottle (`Restrict`) — the bottle whose add triggered it; ownership enforced in the decorator |
| `RespondedAt` | `DateTime?` | Set on approve/reject |

### Design
- **The `Offer` index pattern:** the decorator's dedupe pre-checks (existing product / existing pending request with the
  same key) are a friendly fast path; `ProductRequestService` maps the `DbUpdateException` race loser to `Conflict` (on
  create AND on the approve-time product insert).
- Per-user cap: **25 open requests**.
- **Years (#59):**
  - create and approve check the effective years with `ProductYears.Problem`;
  - an approval override of either year replaces the request's two together (`ProductYears.Effective`), and the new
    product gets them;
  - a bottle added unlinked files its request with its `VintageYear` when its name shows that year.
- Sanity bounds (create + approve effective values): barcode digits-only 8–14, age 1–100, ABV 1–96, volume 20–6000.
  Approve additionally validates the effective `Category` (enum-defined) and effective `DistilleryId` (exists
  non-deleted).
- **Approve** (admin-only):
  - optional field overrides (`override ?? request value`) or `ExistingProductId` (link instead of create);
  - `UseSourceBottleImage` copies the source bottle's primary image URL (explicit `ImageUrl` override wins; ignored on
    the `ExistingProductId` path; missing bottle/images → null, never an error);
  - an explicit `ImageUrl` must be an upload of this site (see Admin corrections → Image), else `400`; the admin page
    sends none and says the image is uploaded on the product page (`productRequests.imageHint`);
  - creates the `Product` (`Origin = Approved`, key recomputed from effective values), marks the request, and links
    the source bottle if still unlinked;
  - then **retro-links** identical unlinked bottles (SQL pre-filter on `Category`/`Age`/`VolumeMl`, in-memory exact
    `ProductKey` comparison without vintage — silent, no owner notifications);
  - records the barcode of every bottle it linked, the source bottle and the twins, for its own owner
    (`ProductBarcodeRecorder`, #49);
  - finally evaluates the **requester's** badges (`BadgeTrigger.ProductRequestApproved` → `FirstCatalogProduct`).
- **Reject** sets `AdminNote` + `RespondedAt` — no badge evaluation.
- **Withdraw** = the requester soft-deletes an own **pending** request.
- A rejected key may be requested again (the index only guards `Pending`).

### API endpoints (`/api/product-requests`, all `[Authorize]`)
- `POST /api/product-requests` — manual request (`409` duplicate)
- `GET /api/product-requests/mine` — own requests, newest first
- `DELETE /api/product-requests/{id}` — withdraw own **pending** request
- `GET /api/product-requests?status=Pending` — admin queue (`403` non-admin)
- `PATCH /api/product-requests/{id}/approve` — admin; body `ResolveProductRequestRequest` (**required** — send at least
  `{}`)
- `PATCH /api/product-requests/{id}/reject` — admin; body `RejectProductRequestRequest` (**required** — send at least
  `{}`)

## Related rules
- A bottle is linked when it is added (`BottleService.AddBottleAsync`, `.claude/rules/domain/bottles.md`).
- A bottle takes its product's `ImageUrl` through `POST /api/bottles/{bottleId}/images/link`
  (`.claude/rules/domain/bottles.md`, Image endpoints).
- Approve and reject send `ProductRequestApproved` / `ProductRequestRejected` (`.claude/rules/domain/notifications.md`);
  approve evaluates the requester's badges (`FirstCatalogProduct`, `.claude/rules/domain/badges.md`).
- `CanonicalKey` is the price key of every linked bottle (`.claude/rules/domain/pricing.md`, Price key rule), so an edit
  that changes it, or a merge, moves those bottles to another snapshot.
- A merge moves bottles (`Bottle.ProductId`, `.claude/rules/domain/bottles.md`) and wishes (`WishListItem.ProductId`,
  `.claude/rules/domain/wish-list.md`) to the product that stays.
- The edit and merge dialogs on `/product/:id`: `.claude/rules/frontend/routing.md`,
  `.claude/rules/frontend/shared-components.md`.
- The `/catalog` and `/product/:id` pages: `.claude/rules/frontend/routing.md`.
- The home feed links a followed collector's review of a linked bottle to its product page
  (`.claude/rules/domain/news.md`).
- A wish list item can target a product (`WishListItem.ProductId`); only a listing of a bottle linked to it matches, and
  the product page has a "Want it" button that adds one (`.claude/rules/domain/wish-list.md`).
- The distillery page lists a distillery's products through the browse's `distilleryId`, and the product page links
  its distillery there (`.claude/rules/domain/distilleries.md`).
- The product page lists the running auctions of the product, as `AuctionCardView` cards under "Аукциони"
  (`product.auctions`), shown only when there is one (`.claude/rules/domain/auctions.md`).

Design records (the specs, written before the code): `docs/features/product-catalog/`; for the public catalog and
the product page, `docs/features/product-page/`; for barcodes, `docs/features/barcode-scanning/`.
