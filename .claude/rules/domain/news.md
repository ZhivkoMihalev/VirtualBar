---
paths:
  - "**/*News*"
  - "**/news*"
  - "**/*Feed*"
  - "**/HomePage*"
---

# News

## NewsPost
| Property | Type | Notes |
|---|---|---|
| `CoverImageUrl` | `string?` | Optional cover image (shared across languages) |
| `AuthorId` | `Guid` | FK → AppUser |

- Has `ICollection<NewsPostTranslation> Translations` and `ICollection<NewsPostDistillery> Distilleries` (#142).
- The flat `Title`/`Excerpt`/`Content` columns were removed by migration — all text is in the translations table.
- Admin-only write (`IsAdmin` check in `NewsValidationDecorator`). Public read via `GET /api/news?lang=bg` and
  `GET /api/feed?lang=bg`.

## NewsPostDistillery (#142)
A distillery a post is about: the post also shows on that distillery's page. Composite PK: `(PostId, DistilleryId)`.
No `BaseEntity`. Cascade delete from `NewsPost`, `Restrict` to `Distillery`, index on `DistilleryId`.
| Property | Type |
|---|---|
| `PostId` | `Guid` |
| `DistilleryId` | `Guid` |

- A post names any number of distilleries, at most 10 (`DistilleryProfileLimits.MaxNewsDistilleries`); the owner chose
  tags on the existing posts over a separate kind of post, and several distilleries per post (2026-11-29, #142).
- `CreateNewsPostRequest` and `UpdateNewsPostRequest` carry `DistilleryIds`. `NewsValidationDecorator` drops repeats
  and answers `400` for more than 10 or for an unknown or deleted distillery ("Distillery not found."). A JSON null is
  no tags.
- An update replaces the tags like the cover: the ones it leaves out are removed physically, so a client echoes them.
- `NewsPostDto.Distilleries` and the feed's `FeedItemDto.PostDistilleries` are the live distilleries by name
  (`DistilleryLinkDto`: `Id`, `Name`), from the one projection `NewsService.DistilleryLinks`.

## API endpoints (`/api/news`)
- `GET /api/news?skip=&take=&lang=&distilleryId=` — `[AllowAnonymous]`; newest first. `distilleryId` (#142) keeps the
  posts that name that distillery, for its page; an unknown or deleted one → `404`.
- `GET /api/news/{id}?lang=` — `[AllowAnonymous]`; `404` unknown or deleted.
- `POST /api/news`, `PUT /api/news/{id}`, `DELETE /api/news/{id}` and `POST /api/news/upload-cover` — admin only (`403`
  for a collector).

## NewsPostTranslation
Composite PK: `(PostId, LanguageCode)`. Cascade delete from `NewsPost`.
| Property | Type | Notes |
|---|---|---|
| `PostId` | `Guid` | FK → NewsPost |
| `LanguageCode` | `string` | e.g. `"bg"`, `"en"` |
| `Title` | `string` | |
| `Content` | `string` | Full article body |

`NewsService.Resolve(post, lang)` returns the translation matching `lang`, falls back to `"bg"`. Bulgarian translation is required — enforced in `NewsValidationDecorator`.

## Home feed (`GET /api/feed?skip=&take=&lang=`)
`[AllowAnonymous]`; `FeedService.GetFeedAsync` → `List<FeedItemDto>`, newest first.
- **The home page** (`HomePage`, #127) pages it with `useInfiniteQuery` (query key `['feed', lang]`), 20 items a page
  (`FEED_PAGE_SIZE`), and a "Покажи още" button (`home.loadMore`, `home.loadingMore` while it loads).
  - Each request asks for one item more than a page (`skip` = pages loaded × 20, `take` = 21) and shows 20: a 21st item
    means there is more, with no count query and no change to the API.
  - An item that arrives while the collector reads pushes the older ones down, so a next page can start with items
    already shown. `uniqueFeedItems` (`src/lib/feedItems.ts`) keeps the first of each, by the key the list renders
    (`feedItemKey`: `news-<postId>`, `review-<reviewId>`, `<type>-<bottleId>`).
  - A failed next page shows `home.errorLoading` under the list and keeps the button; the items already loaded stay.
- `FeedValidationDecorator`: a negative `skip` becomes 0, a `take` outside 1–100 becomes 20, a blank `lang` becomes `bg`.
- `FeedItemType` (append-only): `News`, `NewBottle`, `ForSale`, `Reviewed`.
- **News:** non-deleted posts, translated like `NewsService.Resolve` (`lang`, falling back to `bg`), with the
  distilleries each one names (`PostDistilleries`, #142).
- **The news card** is `NewsPostCard` (`.claude/rules/frontend/shared-components.md`), shared with the distillery page.
  It names a post's distilleries, each linked to `/distillery/:id`. Edit and delete are passed only for an admin.
- **The admin's form** (`PostFormSheetBody` in `HomePage`) has a "Дестилерии" field (`home.postDistilleriesLabel`):
  `DistillerySelect` adds one distillery at a time as a removable chip, up to 10, and the form sends them as
  `distilleryIds` on create and update.
  - It asks for what `NewsValidationDecorator` requires (#157): the Bulgarian title and content, and in English both
    or neither. A missing field is named under itself (`home.postValidationRequired`,
    `home.postValidationContentRequired`, `home.postValidationEnTitleRequired`,
    `home.postValidationEnContentRequired`), the tab with an error gets a red dot and opens, Bulgarian first, and
    nothing is sent. Before, the API's `400` showed only a generic error.
- **Followed activity**, only for a logged-in collector who follows someone:
  - `NewBottle`: a followed collector's non-deleted bottle, at its `CreatedAt`;
  - `ForSale`: their listed bottle, at its `ForSaleAt`;
  - `Reviewed`: their non-deleted review of a non-deleted bottle, at the review's `CreatedAt` (an edit does not bring it
    back to the top). A review of their own bottle shows too.
- `NewBottle` and `ForSale` items carry `ProductBrand` when the bottle is linked to a non-deleted product, with the same
  fallback to its distillery as a review (#205). Their card (`BottleActivityCard` in `HomePage.tsx`) is titled with the
  bottle's name and that brand, "Lagavulin · 16 Year Old", once (`withBrand`: "Aperol"); an unlinked bottle by its name.
- Each source, the news included, loads exactly its newest `skip + take` items (added as `long`, so a huge `skip` cannot
  overflow). The page is cut from the merge of every source, so no source can put more on it, and a page deep in one
  source still gets every item it needs from it (#91: a fixed 50 news posts once left a page past the 50th empty).

### A `Reviewed` item
- `ActorUserId` / `ActorDisplayName` / `ActorAvatarUrl`: the reviewer. `BottleUserId` / `BottleUserDisplayName` stay
  the bottle's owner, who need not be the reviewer.
- `ReviewScore`; `ReviewSummary`, whole up to `FeedService.ReviewSummaryMaxLength` (280) characters, else cut at the last
  space that fits with "…" (a blank summary is `null`); `ReviewFlavors`, the first `FeedService.ReviewFlavorsShown` (3)
  in enum order.
- `ProductId` / `ProductName` / `ProductBrand` when the bottle is linked to a non-deleted product; the brand falls back
  to the product's non-deleted distillery, as the catalog does.
- The card (`ReviewActivityCard` in `HomePage.tsx`) reads "X оцени Y" (`home.rated`). Its title links to
  `/product/:id` under the product name and brand when the bottle is linked, else to the owner's bar `/bar/:userId`
  under the bottle name, with "от бара на …" (`home.fromBarOf`) when the owner is not the reviewer.
  - The brand under the product name follows the catalog card: none under a name that already starts with it, ignoring
    case, such as "Jameson 18 Year Old" (`brandToShow` in `src/lib/productName.ts`, #189).
- On a phone the card hides the bottle picture, so the review's text gets the whole width.

## Related rules
- The feed also shows the new bottles and listings of followed collectors (`.claude/rules/domain/bottles.md`,
  `.claude/rules/domain/follows.md`) and their reviews (`.claude/rules/domain/reviews.md`).
- A review of a linked bottle links to its product page (`.claude/rules/domain/catalog.md`).
- A post's distilleries, and the distillery page that lists their news (`.claude/rules/domain/distilleries.md`).
