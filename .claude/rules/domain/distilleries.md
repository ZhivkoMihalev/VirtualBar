---
paths:
  - "**/*Distiller*"
  - "**/distiller*"
  - "**/CommunityAggregates*"
  - "**/UploadFolder*"
---

# Distilleries

## Distillery
| Property | Type | Notes |
|---|---|---|
| `Name` | `string` | Unique index |
| `Country` | `string?` | |
| `Region` | `string?` | |
| `FoundedYear` | `int?` | Admin-written (#142): 1500 to the current year |
| `WebsiteUrl` | `string?` | Admin-written (#142): an absolute `https://` URL with a host, `nvarchar(500)` — see below |

- Has `ICollection<DistilleryCategory> Categories`, `ICollection<Bottle> Bottles`, and the admin-written profile:
  `ICollection<DistilleryTranslation> Translations` and `ICollection<DistilleryPhoto> Photos` (#142).
- Seeded on startup by `DistillerySeeder` with **top-up semantics**: inserts distilleries missing by name
  (case-insensitive) and missing `(DistilleryId, Category)` pairs, strictly insert-only, never updates existing rows.
  ~950 distilleries in 963 name/category pairs, across Whisky/Rum/Vodka/Cognac/Brandy/Tequila/Gin.
  - So a restart never touches a profile: the seeder never writes its columns or tables
    (`DistillerySeederTests.SeedDistilleriesAsync_WhenRunAgain_KeepsTheAdminWrittenProfile`).
- **No `POST /api/distilleries`** — seeder is the single source of truth. Its `Name`, `Country`, `Region` and
  categories cannot be edited either: a renamed distillery would come back as a duplicate at the next startup.

## DistilleryCategory
Composite PK: `(DistilleryId, Category)`. No `BaseEntity`. Cascade delete from `Distillery`.
| Property | Type |
|---|---|
| `DistilleryId` | `Guid` |
| `Category` | `SpiritCategory` |

## DistilleryTranslation (#142)
A distillery's description and history in one language. Composite PK: `(DistilleryId, LanguageCode)`. No
`BaseEntity`. Cascade delete from `Distillery`. A profile update replaces the rows, removing a language it leaves out.
| Property | Type | Notes |
|---|---|---|
| `DistilleryId` | `Guid` | FK → Distillery |
| `LanguageCode` | `string` | `bg` or `en`, `nvarchar(8)` |
| `About` | `string` | Plain text with paragraphs, at most 10,000 characters |

## DistilleryPhoto (#142)
A photo an admin uploaded. `BaseEntity` (soft delete); index `(DistilleryId, IsDeleted)`.
| Property | Type | Notes |
|---|---|---|
| `DistilleryId` | `Guid` | FK → Distillery (`Restrict`) |
| `Url` | `string` | Always `/uploads/distilleries/<guid><ext>`, made by the server for this photo alone |
| `IsPrimary` | `bool` | The page's header; exactly one live photo is primary while the distillery has any |
| `SortOrder` | `int` | The gallery order |

## API endpoints (`/api/distilleries`)
- `GET /api/distilleries?category=Rum` — `[AllowAnonymous]`; every live distillery by name, optionally of one
  category → `DistilleryDto`.
- `GET /api/distilleries/{id}?lang=bg` — `[AllowAnonymous]`; the distillery page (#129) → `DistilleryDetailDto`;
  `404` unknown or deleted distillery (`DistilleryValidationDecorator`). A blank `lang` reads as `bg`.
- **Admin only** (`[Authorize]`; `DistilleryValidationDecorator` answers `403` unless `ICurrentUser.IsAdmin`, then `404`
  for an unknown or deleted distillery), #142:
  - `GET /api/distilleries/{id}/profile` → `DistilleryProfileDto`: `FoundedYear`, `WebsiteUrl` and every translation,
    Bulgarian first, for the admin's form.
  - `PUT /api/distilleries/{id}/profile` (`UpdateDistilleryProfileRequest`) replaces the year, the website and the
    translations → the saved `DistilleryProfileDto`. See Profile below for the `400`s.
  - `POST /api/distilleries/{id}/photos` (multipart `file`) → `DistilleryPhotoDto`. `400` no file, not JPEG, PNG or
    WebP (`ImageUploadTypes`), over 10 MB, or 20 live photos already.
  - `DELETE /api/distilleries/{id}/photos/{photoId}` → `204`; `404` when it is not a live photo of this live
    distillery.
  - `PUT /api/distilleries/{id}/photos/order` (`ReorderDistilleryPhotosRequest.PhotoIds`) → the photos in their new
    order; `400` unless the ids are exactly the distillery's live photos, each once.
- The bounds live in `DistilleryProfileLimits` (`VirtualBar.Application/Common`).

## The distillery page (#129)
- `DistilleryService.GetDistilleryAsync` computes everything on read: no stored aggregates.
  - `Id`, `Name`, `Country`, `Region` and `Categories` (in enum order).
  - The profile (#142): `About` in `lang`, else Bulgarian, else null (as the news falls back), `FoundedYear`,
    `WebsiteUrl`, and `Photos`: the live photos, the primary first, then by `SortOrder`.
  - `ProductsCount`: its live catalog products (`Product.DistilleryId`).
  - Over **every live bottle whose own `DistilleryId` is this one**, linked to a catalog product or typed by hand (the
    owner's decision, 2026-11-29): `AverageScore` (1 decimal) and `ReviewsCount` of their live reviews, the top-3
    `TopFlavors`, `OwnersCount` and the top 20 `Owners` ranked by physical bottles (`Sum(Quantity)`), and
    `ListingsCount`, the bottles for sale.
- A bottle linked to one of its products but naming no distillery of its own does not count: a bottle's own fields
  are its display truth (`.claude/rules/domain/bottles.md`).
- The page is the same for every caller: it gives only how many bottles are for sale, never the listings (seller,
  price), so it needs no `ICurrentUser`. The listings are on the products' pages (the owner's decision, 2026-11-29).
- `CommunityAggregates` (top flavors, top owners, score rounding) is shared with the product page, so both pages rank
  owners and flavors the same way, with the same tie-break as a single bottle's flavors.
- Its products come from the catalog browse with `distilleryId` (`.claude/rules/domain/catalog.md`). A product with only
  a brand and no `DistilleryId` (blends) is on no distillery page.
- Its news is every post that names it (`GET /api/news?distilleryId=`, `.claude/rules/domain/news.md`).
- Not built: a `/distilleries` index (later, the owner's decision, 2026-11-29).

## Profile (#142)
Only an admin writes it; nothing is imported or scraped. The owner's decisions (2026-11-29), recorded in #142:
- **Text:** plain text with paragraphs (no Markdown), in `bg` and `en`.
  - `UpdateProfileAsync`'s decorator refuses a language other than `bg`/`en` and a language given twice, trims every
    `About`, drops a blank one, refuses one over 10,000 characters, and requires Bulgarian as soon as there is any text.
  - No translations at all clears the description.
- **Facts:** `FoundedYear` between 1500 and the current year, or null; `WebsiteUrl` trimmed, blank → null, else an
  absolute `https://` URL with a host and at most 500 characters (`DistilleryProfileLimits.IsValidWebsiteUrl`). Any
  other scheme (`http:`, `javascript:`, `data:`) is refused, since the page renders it as a link. No owning group and no
  map.
- **Photos:**
  - `AddPhotoAsync` saves the file under `wwwroot/uploads/distilleries/` with the extension of the checked content type,
    never the client's file name, and adds the photo after the highest live `SortOrder`. A distillery's first photo
    becomes its primary.
  - `ReorderPhotosAsync` sets `SortOrder` from the order sent and makes the first one the primary.
  - `DeletePhotoAsync` soft-deletes the photo; deleting the primary makes the next one in the gallery the primary.
    Then it removes the file, which belongs to that photo alone. The path goes through `UploadFolder.FilePathOf`, so
    nothing outside `/uploads/distilleries/` is touched (#134).
  - A file that is there but cannot be removed (`IOException`, `UnauthorizedAccessException`) is caught in the decorator:
    the deleted row is saved first, so the answer is still a success, and a warning is logged.
  - No captions; the header is the primary gallery photo, not a separate cover field.

## Related rules
- `Bottle.DistilleryId`, `WishListItem.DistilleryId` (an exact-match criterion) and `Product.DistilleryId` point here:
  `.claude/rules/domain/bottles.md`, `.claude/rules/domain/wish-list.md`, `.claude/rules/domain/catalog.md`.
- A product seed row whose distillery name is unknown loses its FK (`.claude/rules/domain/catalog.md`, Seeding).
- The `/distillery/:id` page, its admin editor and the links to it from the catalog cards, the product page, the bottle
  panel and the news cards: `.claude/rules/frontend/routing.md`, `.claude/rules/frontend/shared-components.md`.
- The page's "I want a bottle from …" button adds a distillery wish (`.claude/rules/domain/wish-list.md`).
- A news post can name distilleries (`NewsPostDistillery`, `.claude/rules/domain/news.md`).
- The bottle images use the same `UploadFolder` (`.claude/rules/domain/bottles.md`, Image endpoints).
