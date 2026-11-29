---
paths:
  - "**/*Distiller*"
  - "**/distiller*"
  - "**/CommunityAggregates*"
---

# Distilleries

## Distillery
| Property | Type | Notes |
|---|---|---|
| `Name` | `string` | Unique index |
| `Country` | `string?` | |
| `Region` | `string?` | |

- Has `ICollection<DistilleryCategory> Categories` and `ICollection<Bottle> Bottles`.
- Seeded on startup by `DistillerySeeder` with **top-up semantics**: inserts distilleries missing by name
  (case-insensitive) and missing `(DistilleryId, Category)` pairs, strictly insert-only, never updates existing rows.
  ~950 distilleries in 963 name/category pairs, across Whisky/Rum/Vodka/Cognac/Brandy/Tequila/Gin.
- **No `POST /api/distilleries`** — seeder is the single source of truth.

## DistilleryCategory
Composite PK: `(DistilleryId, Category)`. No `BaseEntity`. Cascade delete from `Distillery`.
| Property | Type |
|---|---|
| `DistilleryId` | `Guid` |
| `Category` | `SpiritCategory` |

## API endpoints (`/api/distilleries`, both `[AllowAnonymous]`)
- `GET /api/distilleries?category=Rum` — every live distillery by name, optionally of one category → `DistilleryDto`.
- `GET /api/distilleries/{id}` — the distillery page (#129) → `DistilleryDetailDto`; `404` unknown or deleted
  distillery (`DistilleryValidationDecorator`).

## The distillery page (#129)
- `DistilleryService.GetDistilleryAsync` computes everything on read: no stored aggregates, no migration.
  - `Id`, `Name`, `Country`, `Region` and `Categories` (in enum order).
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
- Not built: a `/distilleries` index (later, the owner's decision, 2026-11-29), and a description, history, photos or
  news of a distillery, for which there is no data yet.

## Related rules
- `Bottle.DistilleryId`, `WishListItem.DistilleryId` (an exact-match criterion) and `Product.DistilleryId` point here:
  `.claude/rules/domain/bottles.md`, `.claude/rules/domain/wish-list.md`, `.claude/rules/domain/catalog.md`.
- A product seed row whose distillery name is unknown loses its FK (`.claude/rules/domain/catalog.md`, Seeding).
- The `/distillery/:id` page and the links to it from the catalog cards, the product page and the bottle panel:
  `.claude/rules/frontend/routing.md`, `.claude/rules/frontend/shared-components.md`.
- The page's "I want a bottle from …" button adds a distillery wish (`.claude/rules/domain/wish-list.md`).
