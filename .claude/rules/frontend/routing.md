---
paths:
  - "VirtualBar.Web/src/App.tsx"
  - "VirtualBar.Web/src/contexts/AuthContext*"
  - "VirtualBar.Web/src/pages/**"
  - "VirtualBar.Web.Tests/unit/pages/**"
  - "VirtualBar.Web.Tests/e2e/**"
---

# Routing

## Routes
- `/` is `HomePage.tsx` (public news/social feed).
- **Public:**
  - `/browse` (`BrowsePage`), `/bar/:userId` (`PublicBarPage`, a collector's public bar). A visitor sees which bottles
    are for sale, but not their asking price: the API sends none, and `BottleDetailPanel` shows a login link in its
    place (#103). A logged-in collector also sees the collector's deal ratings under the stats (`UserRatingsSummary`,
    #128); a visitor sees none, and the page asks for none;
  - `/marketplace` (`MarketplacePage`) is reachable by anyone, but its content is for logged-in collectors: a visitor
    sees a login gate (`LoginGate`, `marketplace.loginGate*` keys) with "log in" and "register" links, and the page sends
    no marketplace or wish list request (#100). `GET /api/bottles/marketplace` and `GET /api/wishlist/all` are
    `[Authorize]`;
  - `/catalog` (`CatalogPage`), `/product/:id` (`ProductPage`) and `/distillery/:id` (`DistilleryPage`, #129);
  - `/auctions` (`AuctionsPage`) and `/auction/:id` (`AuctionPage`, #215): a visitor sees the running auctions and an
    auction's page without its bid form; "Продавам" and "Наддавам" are for logged-in collectors
    (`.claude/rules/domain/auctions.md`);
  - `/confirm-email` (`ConfirmEmailPage`);
  - `/forgot-password` and `/reset-password`, the password reset pages (`.claude/rules/domain/users.md`).
- `/login` and `/register` send a logged-in user to `/`. Login and register redirect to `/` after success.
- **The login takes no place in the browser's history (#285):** both forms go on with `replace`, and the links between
  them use `replace` too. So one press of back after a login or a registration shows the page it started from. Left in the
  history, the form led forward again, and the first press seemed to do nothing. `App.test.tsx` checks it on the real
  routes.
- **Back to the page that asked for the login (#215):** a link to `/login` may carry `state: { from: '<path>' }`, as the
  auction page's "Влез, за да наддаваш" does. A successful login then goes one step back in the history, to that page, and
  `/login` sends a logged-in user to the path. So `from` must be the page the link stands on, and the link itself must not
  use `replace`. `returnPath` in `src/lib/returnPath.ts` reads it: only a path of this app counts (one leading `/`,
  not `//` or `/\`), so a state holding another site's address is ignored and the login goes on as without one.
- **Protected:** `/dashboard` (the user's own virtual bar), `/offers` (the Offers page: the two-step deal of
  `.claude/rules/domain/offers.md`), `/profile`.
- **Admins only:** `/admin/product-requests` (`ProductRequestsAdminPage`) and `/admin/barcodes`
  (`ProductBarcodesAdminPage`: the barcodes collectors gave products, with a search, "show more" and a confirmed
  removal, #49); `AdminRoute` sends anyone else to `/`, and the NavBar links them for admins only.
  - The barcodes list names each product with its brand, "Johnnie Walker · Red Label", once: "Aperol", not "Aperol ·
    Aperol" (`withBrand` in `src/lib/productName.ts`, #189).
- There is **no `/messages` page** (the path redirects to `/`): messaging is handled entirely by the floating
  `ChatWidget`.
- Any other path redirects to `/`.

## Email confirmation
`Identity:RequireConfirmedEmail` is on by default outside Development.
- Register then answers with an empty token and `requiresEmailConfirmation: true`, so `AuthContext.register` stores
  nothing and returns `'emailConfirmationRequired'`, and `RegisterPage` shows "check your email".
- The link in the email opens `/confirm-email?email=…&token=…` (`ConfirmEmailPage`, public), which calls
  `POST /api/auth/confirm-email` once on load.
- `ResendConfirmation` (`POST /api/auth/resend-confirmation`) is offered there when the link is invalid or expired, on
  the check-your-email screen, and under a login refused with `EmailNotConfirmed`.
- If the confirmation email fails to send, register still answers `requiresEmailConfirmation: true` (the account
  already exists; `AuthService` logs the error). The user lands on "check your email" and recovers with
  `ResendConfirmation` once email works again.

## Catalog (`/catalog`)
- The catalog keeps its search term, category and order in the URL (`?q=&category=&sort=`; typing replaces the history
  entry, a category or sort choice pushes one), so back/forward and shared links reproduce the view.
- The sort control (#56) is a shadcn `Select` next to the search box, labelled `catalog.sortLabel`, with one
  `catalog.sort<Value>` option per `ProductSort`.
  - The default order for the current term (`Name`, or `Relevance` with a term) is left out of the URL; an unknown
    `sort` value is ignored, and `Relevance` without a term reads as `Name`, as on the server.
  - "Best match" (`Relevance`) is offered only while there is a term.
  - The sort is part of the query key, so a new order starts again from page 1.
- It pages with `useInfiniteQuery` and a "show more" button.
- Each card is a `ProductCardView` (`.claude/rules/frontend/shared-components.md`): the product link, and under it a link
  of its own to the product's distillery page (#129).
- The search box keeps what is typed in its own state and writes it to the URL. It is **not** bound to
  `searchParams` directly.
  - Why: React Router commits a URL change in a transition, so a box bound to the URL is re-rendered with the old value
    before the new one lands, and fast typing lost letters ("Lagavulin" became "gvlin" at 80 ms a key).
  - The box takes the URL's term only on a POP (back/forward); `catalog-browse.spec.ts` types at full speed to keep it
    that way.

## Product page (`/product/:id`)
- Shows the price estimate only to logged-in users (`/api/prices` is `[Authorize]`; an anonymous call would
  401-redirect to `/login`).
- Shows the listings ("За продан") only to logged-in collectors, as on the marketplace. A visitor sees only how many
  there are (`product.listingsCount_one`/`_other`, from `ProductDetailDto.ListingsCount`) and a "Влез, за да ги видиш"
  link to `/login` (`ListingsLoginGate`); with none for sale, the same empty text as a collector (#102). The API sends a
  visitor no listings anyway.
- Opens a listing in `BottleDetailPanel`, queried as `['bottles', ownerId, bottleId]`, so the panel's own
  `['bottles', ownerId]` invalidations refresh it.
- Renders a "not found" state for an unknown id instead of redirecting.
- The line under the product's name holds the brand and the distillery, "Caorunn · Balmenach":
  - the distillery is linked to its `/distillery/:id` page (#129);
  - the brand is left out when it is the distillery's name, or when the name already starts with it, ignoring case, as
    on the catalog card (#183): "Jameson 18 Year Old" shows only "Jameson Distillery", and "Aperol", with no
    distillery, no line at all.
- **An admin** gets "Редактирай" (`product.edit`) and "Слей с друг продукт" (`product.merge`) above the header (#126),
  which open `ProductEditDialog` and `ProductMergeDialog` (`.claude/rules/frontend/shared-components.md`). A collector
  and a visitor see neither.
- Offers a logged-in collector a "Want it" button that adds the product to their wish list
  (`.claude/rules/domain/wish-list.md`).
- A dated product (#59) shows its year as a badge next to its category: `product.vintageBadge` ("Реколта 1988") for a
  `vintageYear`, `product.releaseBadge` ("Издание 2021") for a `releaseYear`.
- When its line has other years, `LineYears` lists them under the header as "Други реколти" / "Други издания"
  (`product.otherVintages` / `product.otherReleases`): every year of the line oldest first, this one in its place marked
  `aria-current="page"` and "тази" (`product.thisYear`), the others linked to their pages with their score and listings
  count. The line itself comes from the API (`.claude/rules/domain/catalog.md`, Years).

## Distillery page (`/distillery/:id`)
The public page of a distillery (#129), from `GET /api/distilleries/{id}?lang=` (`.claude/rules/domain/distilleries.md`).
The query key carries the page's language (`['distilleries', 'detail', id, lang]`), so the description follows it.
- The header: the primary photo as a wide banner (#142), the name, region and country, "Основана през 1815 г."
  (`distillery.founded`), a "Уебсайт" link (`distillery.website`, a new tab with `rel="noopener noreferrer"`), the
  category badges, and three numbers: catalog products, collectors and bottles for sale (`distillery.productsStat`,
  `ownersStat`, `listingsStat`).
- **The profile (#142)**, each section shown only when it has something, so a distillery without one looks as before:
  - "За дестилерията" (`distillery.about`): the text with its paragraphs, cut after about 600 characters with
    "Покажи още" / "Покажи по-малко";
  - "Снимки" (`distillery.photos`): the photos after the header as thumbnails; one opens full size in a dialog with
    previous/next, the arrow keys and Escape;
  - "Новини" (`distillery.news`): the posts that name it (`GET /api/news?distilleryId=`), as `NewsPostCard`s, three at a
    time with "Покажи още"; each request asks for one more than a page, so a fourth post means there is more.
- **An admin** gets "Редактирай профила" (`distillery.editProfile`), which opens `DistilleryProfileDialog`
  (`.claude/rules/frontend/shared-components.md`).
- "Оценка на общността" (`ReviewsAggregate`) and "Колекционери" (`OwnerChip`, with "and N more"), as on the product
  page.
- "За продан" gives everyone only the count (`distillery.listingsCount_one`/`_other`); the sellers and prices are on the
  products' pages. With products, "Покажи първо продуктите с обяви" (`distillery.sortByListings`) sets their order to
  `ForSale` and scrolls to them; it is hidden once that is the order.
- "Продукти": the distillery's catalog products from `browseProducts({ distilleryId })`, as `ProductCardView` cards
  without the distillery link (`showDistillery={false}`), paged with `useInfiniteQuery` and "show more".
  - The sort control offers every `catalog.sort<Value>` but `Relevance`, since the page has no search term.
  - The order is kept in the URL (`?sort=`); the default `Name` is left out, and an unknown value reads as `Name`.
  - A distillery with no products sends no browse request.
- A logged-in collector gets "Искам бутилка от <name>" (`WantBottleButton`), which adds a wish for the distillery
  (`.claude/rules/domain/wish-list.md`).
- Renders a "not found" state for an unknown id, and retries any other error three times, as the product page does.
