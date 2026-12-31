---
paths:
  - "**/BottleNotificationName*"
  - "**/ProductMapping*"
  - "**/productName*"
  - "VirtualBar.Application/DTOs/**"
  - "VirtualBar.Infrastructure/Services/**"
  - "VirtualBar.Web/src/components/**"
  - "VirtualBar.Web/src/pages/**"
---

# A bottle's name with its brand

A bottle picked from the catalog takes the product's name, and the catalog's names often leave the brand out
("16 Year Old"). A place that shows the name alone does not say whose bottle it is. This was fixed one place at a time,
nine times (#159, #179, #181, #183, #189, #205, #259, #287, #298), so every new place follows this rule.

## The rule
- **A bottle linked to a live catalog product is named with the product's brand, once:** "Lagavulin · 16 Year Old".
  - A name that already starts with the brand, ignoring case, stays as it is: "Roku Gin", "Aperol", "Jameson 18 Year Old".
  - A product without a brand takes the name of its live distillery.
- **Any other bottle keeps its own name:** an unlinked one, one whose product is deleted, and one whose product has
  neither a brand nor a live distillery.
- Where the distillery stands beside the name, the brand is left out when it is the distillery's name
  (`ProductCardView`, `ProductPage`, the title of `BottleDetailPanel`, the lot on `AuctionPage`).
- A name someone typed (a wish's label, an auction's title) is never changed.

## Backend
- **A text** (a notification, an auction's title): `BottleNotificationName.OfAsync`. A stored text keeps the name it was
  made with.
- **A DTO that shows a bottle or a product to others** carries the brand in a field of its own, `ProductBrand`, or `Brand`
  on a product's DTO. It is null when there is none, and the page joins the two.
- **The fallback to the distillery** is `ProductMapping.BrandOf` for a loaded product. SQL cannot call it
  (`.claude/rules/backend/mapping.md`), so it is also written out in the queries of `ProductMapping.ToDto`,
  `ProductCatalogService`, `ProductBarcodeService`, `WishListService`, `FeedService`, `AuctionQueries` and
  `BottleNotificationName`. Change them together.

## Frontend
`src/lib/productName.ts`, never joined by hand:
- `withBrand(name, brand)` gives the whole name in one line;
- `brandToShow(name, brand)` gives the brand for a line of its own, or null when the name already starts with it;
- both take the distillery's name as a third argument where the page shows it beside the name.

## The plain name, on purpose
- Notifications to the bottle's owner, or to someone already in a deal for it: they know the bottle
  (`.claude/rules/domain/notifications.md`).
- The plate under a bottle on the shelf (`BarShelf`), which is small: the owner's decision (#298). The hover card and the
  bottle panel say the brand.
