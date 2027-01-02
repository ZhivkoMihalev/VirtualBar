---
paths:
  - "VirtualBar.Web/src/components/**"
  - "VirtualBar.Web.Tests/unit/components/**"
  - "VirtualBar.Web/src/pages/**"
  - "VirtualBar.Web.Tests/unit/pages/**"
---

# Shared components

- `src/components/NavBar.tsx` — imported by every page.
  - On the left the horizontal logo (`BRAND_HORIZONTAL`, `.claude/rules/frontend/conventions.md`, The brand), linked
    to `/` (#251).
  - Contains `<NotificationBell />` and `<LanguageSwitcher />` in the right slot (authenticated only).
  - The "СЪОБЩЕНИЯ" nav item is a button, not a route link: in the row it calls `toggleInbox()` from `ChatContext`, in
    the mobile menu `openInbox()`, because the menu hides an open chat (#277).
  - The row of links shows only from the width it fits in (`ROW_FROM`, #268): 1024 px for a visitor, 1280 px for a
    collector and 1360 px for an administrator. Below it the menu button takes its place. A link added to the row
    needs these widths measured again, in Bulgarian, the longer of the two.
  - A long display name is cut with "…" to the room left in the row; the account menu and the mobile menu show it whole.
  - The mobile menu scrolls under its X, so on a phone held sideways every item can be reached (#273).
- `src/components/Avatar.tsx` — props: `displayName`, `avatarUrl?`, `size`. Renders `<img>` when avatarUrl present,
  initials div otherwise.
- `src/components/NotificationBell.tsx` — bell icon with gold badge (unread count), dropdown with last 30
  notifications, mark-read / mark-all-read.
  - Polls every 30 s via `refetchInterval`.
  - The list is as high as the room beside the bell, up to 420 px under its header, so on a phone it scrolls in less
    (#270).
  - `onOpenItem` runs when a notification is opened. The bell in the mobile menu closes the menu with it, so the first
    tap goes to the page or the chat (#272). The closing list and menu give the focus back to their buttons only
    while nothing else has it (`keepFocusElsewhere` in `src/lib/focus.ts`).
  - `NewMessage` notifications call `openChat(actorId)` from `ChatContext` instead of navigating.
  - `BadgeEarned` notifications render the translated badge name from `resourceName` and navigate to `/profile` (no
    actor emphasis — actor == recipient).
  - `AddToBarOffered` (#218) has no actor either and navigates to `/offers`. While the buyer has not added the bottle
    it shows `AddToBarChoice` under the text. The bell reads the sent offers (query `['offers', 'sent']`) for where each
    choice stands, only while such a notification is in the list; answering marks it read.
  - The 16 auction notifications (#215) each have a text of their own and open the auction (`/auction/:id`). The job's
    notices, the outbid notice, the admin's cancel and the add-to-bar question name no one (`WITHOUT_ACTOR`). `AuctionAddToBarOffered` offers
    `AddToBarChoice` for a won lot the same way, reading `['auctions', 'bidding']` while such a notification is listed.
- `src/components/AddToBarChoice.tsx` — the buyer's choice about a bought bottle (#218) or a won lot (#215): "Добави в
  бара", plus "Не, благодаря" while unanswered, the caller's `skippedHint` after a "No". The caller passes the choice
  (`barChoice`), the two requests (`add`, `skip`) and the question, so one component serves the bell, the Offers page
  and the auction page; it renders nothing once added. Answering invalidates the offers, auctions, bottles, collection
  value, badges and notifications.
- `src/components/Footer.tsx` — mounted once in `App.tsx`; fully opaque `#07030A` background. The full logo
  (`BRAND_FULL`) above `footer.tagline` (#251).
- `src/components/AuthLayout.tsx` — the login, register, password and email confirmation pages: the language switch, the full logo linked
  to `/` (#251), and the page's card, with an optional `title` above the form (the login and register pages give none,
  the logo names the site).
- `src/components/BottleDetailPanel.tsx` — full-screen overlay for bottle details.
  - Its title says the brand of a catalog bottle, unless the distillery under it already does; the photos and the offer
    form name the bottle with its brand (#298, `.claude/rules/domain/bottle-names.md`).
  - Shows `SaleSection` + `DeleteSection` for the owner.
  - Shows `MakeOfferSection` for non-owners (any authenticated user, regardless of `IsForSale`).
  - Shows a listed bottle to non-owners in `ListingSection`: the asking price (per bottle when several are offered) and
    the available count. A visitor gets no price from the API, so the section shows a "Влез, за да видиш цената" link
    to `/login` (`bottle.loginToSeePrice`) in its place, with the count still visible (#103).
  - For a logged-in collector it also names the seller with their deal ratings in short (#128), read through
    `useUserRatings`; a visitor's panel sends no ratings request.
  - `EstimateSection` (price estimate) for authenticated users only — the `/api/prices` endpoint is `[Authorize]`, so
    rendering it anonymously would 401-redirect to `/login`.
  - `LikesSection`, `ReviewsSection` (aggregate header + one-per-user review form + review list; form
    authenticated-only), and `CommentsSection` (below reviews) for all.
  - `onDelete` prop (DashboardPage only) invalidates bottles query and closes panel.
  - Bottles reserved for buyers (#130, `reservedQuantity`): `QuantitySection` cannot go below the listed plus reserved
    count and says how many are reserved; `SaleSection` offers only the free bottles (`bottle.allReserved` when none);
    `DeleteSection` shows `bottle.removeReserved` instead of the remove button.
  - A bottle that came through a deal shows "Купена от" (`bottle.acquiredFrom`) with the seller linked to their bar. The
    API sends the seller only to a logged-in collector (#261), so a visitor sees no such line.
  - The sale and offer forms offer only `CURRENCIES` from `src/lib/currencies.ts`, EUR by default
    (`.claude/rules/domain/currencies.md`).
  - The owner gets `BarcodeSection`: the bottle's barcode, typed or scanned, saved through an update that echoes the
    whole bottle (`echoBottle`, which `QuantitySection` uses too) (#49).
  - A bottle linked to a catalog product (`productId`) shows a "View product" link (`bottle.viewProduct`, visible to
    everyone) that closes the panel and opens `/product/:id`.
  - The distillery name under the bottle's name links to `/distillery/:id` and closes the panel, when the bottle has a
    `distilleryId` (#129).
  - Auctions (#215): a bottle in a running auction shows "На аукцион" as a link to it, and the owner gets "Пусни на
    аукцион" (`StartAuctionDialog`) while a bottle of the entry is free.
  - Photos (#237): the header photo and a visitor's gallery thumbnails open full size in `PhotoLightbox`, the cover
    first (`orderedPhotos` in `src/lib/bottlePhotos.ts`). The owner gets `PhotosSection` (upload several, remove after
    a question) in place of the gallery, and the sale and the auction wait for a photo
    (`.claude/rules/domain/bottles.md`, Photos of a sale).
- `src/components/BarShelf.tsx` — `VirtualBarScene`, the bar itself, on the public bar (`PublicBarPage`) and on "МОЯТ
  БАР" (`DashboardPage`).
  - Shelves of eight bottles in the bar's order, as many as the bar needs and never fewer than two (#155). Two shelves
    keep the scene at 560 px; each further shelf adds 205 px.
  - A shelf wider than the screen scrolls sideways, its scrollbar hidden, so a phone reaches every bottle. It scrolls
    only sideways: the wheel, or a finger moving up or down, scrolls the page (#306).
  - With `onReorder` (the owner's bar, not while a category is chosen) a bottle dragged onto another takes its place,
    across every shelf; dropped on a shelf's empty space it goes last.
  - The bottles rise in one after another: the first 16 staggered, the rest together with the 16th.
  - The plate under a bottle has its name alone; the card shown on hover says the brand too (#298).
  - The marks of a bottle stand beside its neck: a green dot when it is for sale and a gavel when it is in a running
    auction (`role="img"`, "На аукцион", #215) on the left, the diamond of a limited edition on the right. At the top of
    the slot the row cut them off, and on the lower shelves they stood among the labels of the shelf above (#303);
    `e2e/bar-shelf.spec.ts` measures them on a desktop and a phone.
  - A bottle rises by 6 px (`LIFT`) when pointed at, or when another is dragged onto it, and a dragged one fades. Its card
    stays in place, so the pointer does not lose it. The tallest bottle leaves only 7 px free above it (#307).
  - A bottle's slot reaches 31 px up, over the board and the labels of the shelf above. So a higher shelf's bottles lie in
    front (`layer`, their `zIndex`), also while a lower one is pointed at: a label takes its own clicks and drops, and hides
    the cap of a tall bottle under it (#310). The board lies behind all the bottles.
  - The scene is `isolation: isolate`, so the layers of a bar of many shelves stay below the menu.
  - The brass plaque under the shelves shows the mark (`BRAND_MARK`, a decoration with an empty `alt`) before
    "EST. MMXXVI" (#251).
  - Its `BottleSvg` also draws the bottle in the add form, the bottle panel, `ProductCardView`, the marketplace and the
    product page.
- `src/components/PhotoLightbox.tsx` — a photo at full size in a dialog, with previous and next (round the ends), the
  arrow keys and Escape (#237). The caller owns which photo is open (`index`, null for none, through `onIndexChange`).
  Used by the bottle panel, the auction page's `LotPhotos` and the distillery page's photos; the texts are the `photos`
  namespace.
- The marketplace card (`MarketplacePage`) shows the bottle's photos one at a time, the cover first, with previous,
  next and "2 от 3" past one photo (#237).
- Bottle cards (`BarShelf`, Marketplace) show a gold `★ <avg>` badge when `reviewsCount > 0`.
  - On the bar it sits on the bottle itself, low on its glass, so it stays on the bottle's own shelf. At the top of the
    slot it stood among the name labels of the shelf above (#206); `e2e/bar-shelf.spec.ts` measures it on a desktop
    and a phone.
- `src/components/reviews/ReviewsAggregate.tsx` (average/100, count, top flavors; takes the three values, plus an
  optional `emptyLabel`) and `src/components/reviews/ReviewCard.tsx` — shared by the bottle panel and the product page.
  - Their helpers (`NOTE_FIELDS`, `hasAnyNote`, `formatRelativeTime`) live in `src/lib/reviewFormat.ts`.
- `src/components/PriceEstimateView.tsx` — the presentational estimate block (range, confidence, sources, "as of", "—"
  when nothing is cached).
  - The caller owns the query (`EstimateSection` in the panel for a bottle, `ProductPage` for a product).
- `src/components/CategoryPill.tsx` — the round category filter button (`aria-pressed`) used by Marketplace and the
  catalog.
- `src/components/ProductCardView.tsx` — a catalog product card, used by `/catalog` and the distillery page (#129).
  - The product link holds the image, category, age and volume badges, the name, the brand and the community counts.
  - The brand shows only when it is not the distillery's name and the name does not already start with it: no brand
    under "Aperol" or "Jameson 18 Year Old" (`brandToShow`, #183, `.claude/rules/domain/bottle-names.md`).
  - The distillery gets a link of its own under the card, outside the product link, since a link cannot hold another
    one; `showDistillery={false}` leaves it out (the distillery page, where every card is of that distillery).
- `src/components/NewsPostCard.tsx` — a news post card: the home feed's and the distillery page's (#142).
  - Cover, title, the distilleries the post is about (each linked to `/distillery/:id`), the text cut at 280
    characters with "read more", the author and the date.
  - Edit and delete show only when the caller passes `onEdit` / `onDelete` (the home page, for an admin).
- `src/components/DistilleryProfileDialog.tsx` — the admin's editor of a distillery's profile (#142), opened from the
  distillery page.
  - The form loads `GET /api/distilleries/{id}/profile` (query `['distilleries', 'profile', id]`): BG/EN tabs for the
    description, the founding year and the website.
  - It checks them before sending, with the API's bounds, so the message is in the page's language
    (`distillery.bgRequired`, `foundedInvalid`, `websiteInvalid`; the form is `noValidate`). A blank language is left
    out, so the API removes it.
  - The photos: upload several at once (sent one at a time, in the order picked), move earlier/later, "Направи
    заглавна" (the order request with that photo first), and delete after an `AlertDialog`.
  - Photo errors show inside the dialog, since a toast would sit behind its overlay. Every change invalidates the page's
    query, which holds the photos.
- `src/components/ProductEditDialog.tsx` — the admin's editor of a catalog product (#126), opened from the product page.
  - The form loads `GET /api/products/{id}/edit` (query `['products', 'edit', id]`): every field, the distillery with
    `DistillerySelect`, the category and the kind of year ("Без година", "Реколта", "Издание") as selects.
  - `src/lib/productEdit.ts` turns the stored product into the form (`valuesOf`), checks it with the API's bounds before
    sending (`editProblem`, so the message is in the page's language; the form is `noValidate`), and builds the request
    (`payloadOf`: trimmed, a blank field null, a decimal comma read as a point).
  - A save invalidates `['products']` (the page, the catalog and the search) and closes. A `409` with reason
    `DuplicateProduct` says the product already exists and offers "Слей с другия продукт" (`product.mergeInstead`),
    which opens the merge dialog instead.
  - The image: upload one in place of the current one, or remove it; errors show inside the dialog.
- `src/components/ProductMergeDialog.tsx` — the admin's merge of a duplicate into the product that stays (#126).
  - The product that stays is picked with `ProductSelect`; the product itself is refused (`product.mergeSelf`).
  - The pick runs the dry run as a query (`['productMerge', id, targetId]`, outside `['products']`, so the merge's
    invalidation does not run it again) and lists what would move.
  - "Слей" (`product.mergeConfirm`) merges, invalidates `['products']` but the duplicate's own queries (it answers 404
    now), and opens the product that stays. Closing forgets the pick.
- `src/components/ratings/` — the deal ratings (#128, `.claude/rules/domain/deal-ratings.md`):
  - `Stars` (read out as "4 of 5 stars") and `StarInput` (a radio group, one radio per star) in `Stars.tsx`;
  - `RatingSummaryBadge`: "★ 4,8 (12 оценки)", on the marketplace card, the product page's listings and the panel;
  - `RateDealDialog`: rate the other side of a deal, or change a hidden rating. It takes a `RateableDeal` (the window,
    the caller's rating, and the requests to rate and to change it), so an offer and an auction deal share it;
  - `DealRatingSection`: "Оцени" or the caller's own rating with "Промени оценката" while it is hidden, on "ОФЕРТИ"
    and the auction page;
  - `UserRatingsSummary`: the summary on a public bar, opening the list of ratings with "Покажи още";
  - `useUserRatings` (query `['ratings', userId]`): the first page of a collector's ratings, shared by the bar and the
    panel, for logged-in collectors only.
- `src/components/OwnerChip.tsx` (a collector linked to their bar, `×N` past one bottle) and
  `src/components/PageSection.tsx` (a titled `<section>` with a small caps `<h2>`) — shared by the product page and the
  distillery page.
- `src/components/ReceiptReminder.tsx` — mounted once in `App.tsx` (#130). For a logged-in buyer with offers
  `AwaitingReceipt` (it reads `GET /api/offers/sent`, query key `['offers', 'sent']`) it opens a dialog "Получи ли
  бутилката?" with "Получих бутилката" per purchase and "Още не". A catalog bottle is named with its brand (#287).
  - Auction lots awaiting receipt are listed too (#215, from `['auctions', 'bidding']`): the lot's title linked to its
    auction, "аукцион · спечелен на …" for a won lot or "аукцион · купен на …" for one the seller offered to a next
    bidder (`offeredAt`, #235), and "Получих бутилките".
  - "Към офертите" links to `/offers` only while an offer is listed: that page lists no lots (#235).
  - **When it asks (#235):** once a session, when it starts: after a login, and when the app opens with a saved
    session. Keyed by the token, it reads both lists afresh then (`refetchOnMount: 'always'`, though another page read
    them a moment ago), and asks only about the purchases waiting in that first read. One that starts waiting later
    in the session (the buyer accepts a lot, a seller accepts their offer, the buyer wins an auction) waits for the
    next session; it opened the dialog over the page a second after the buyer's own click.
  - "Още не" stores the session's token in `sessionStorage` (`vbar_receipt_reminder_dismissed`), so it asks again after
    the next login and in a new tab or browser session; storage errors are ignored.
  - It renders nothing for a visitor or when nothing waited as the session started.
- `src/components/ChatWidget.tsx` — floating Facebook Messenger-style chat.
  - `position: fixed; bottom: 0; right: 20px; zIndex: 1000`. Renders only for authenticated users.
  - From 768 px up (`md`), right-to-left: gold circular toggle button (52px, unread badge) → inbox panel (300×480px) →
    active conversation window (320×480px).
  - Below 768 px one panel at a time takes the width of the screen: the inbox, or the open conversation (#262).
    - The toggle button is hidden while the chat is open.
    - The conversation has an arrow back to the inbox (`messages.backToInbox`), and its X closes the whole chat. The
      toggle opens that conversation again.
  - A panel is never higher than the screen (`max-h-dvh`), so its header stays in reach on a phone held sideways.
  - The chat lies above the site's menu, so an open one hides while the menu is open (`data-site-menu` in `NavBar.tsx`)
    and is back as it was once the menu closes (#277).
  - The name in a conversation's title comes from the inbox or from a message the other collector sent. A new
    conversation is in neither, so its name comes from the collector's profile, under the public bar's query key
    (`['profile', userId]`, #263).
  - A long name or last message is cut with "…" in the inbox, so the time and the unread count always show, and a long
    word breaks inside its bubble (#267). Both rely on `ScrollArea` keeping the width of its panel (`conventions.md`,
    App shell and visual theme).
  - Polls inbox every 30 s. Mark-as-read runs automatically when a thread is viewed.
  - A message stays in the field until the server accepts it (#257). A failure keeps the text and shows
    `messages.notSent` above the field until the next attempt; a success removes only the text that was sent, so what
    was typed meanwhile stays.
  - The draft (`ChatDraft`: the text and `notSent`) is kept per conversation in the widget, not in the window, so an
    unsent text or its error never shows up in another collector's conversation, and is there again on coming back. It
    goes with the session (`CollectorChat` is keyed by the user) and with a reload.
  - With the browser offline React Query holds the message ("Изпращане…") and sends it once the connection is back.
- `src/components/BarcodeScannerDialog.tsx` — reads a bottle's barcode with the camera (#49); used by the add form and
  the bottle panel's `BarcodeSection`.
  - `@zxing/browser` over `getUserMedia`, the rear camera (`facingMode: environment`), EAN-13, EAN-8, UPC-A and UPC-E
    only; the library verifies the check digit. It is loaded with a dynamic `import()` when a scan starts, so it is a
    chunk of its own, not part of the main bundle.
  - It hands the first barcode read to `onDetected`; the caller closes it. The camera is stopped on that read and on
    every close.
  - It says why it cannot scan: `insecure` (no `navigator.mediaDevices`: the page is not HTTPS), `denied`
    (`NotAllowedError`, `SecurityError`), `noCamera` (`NotFoundError`, `OverconstrainedError`), `unavailable` (any
    other, e.g. an in-app browser's `NotSupportedError`). The caller's barcode field stays the way in.
- `src/components/ProductSelect.tsx` — the catalog picker: the add form (`DashboardPage`), the wish form on
  `MarketplacePage`, the admin's request queue and `ProductMergeDialog`.
  - Props: `onSelect`, `category?`; it searches `GET /api/products` from 2 characters, 250 ms after the last key.
  - It shows up to 50 results and asks for 51, so a 51st says there are more (`products.truncated`).
  - Each result has its name and age, and under it who made it, the volume and the category: the distillery, or else
    the brand, unless the name already starts with it ("Aperol" has "700 мл · Other" under it, #189).
- `src/components/DistillerySelect.tsx` — autocomplete dropdown for selecting a distillery.
  - Props: `value`, `onChange`, `category?`.
  - ARIA roles (`combobox`/`listbox`/`option`), keyboard navigation (ArrowUp/Down/Enter/Escape), scroll-into-view.
  - Fetches from `GET /api/distilleries?category=...`, `queryKey: ['distilleries', category ?? 'all']`, staleTime 5 min.
- `src/components/BadgeChip.tsx` — circular gold-bordered achievement medallion.
  - Static `badgeType → lucide icon` map (24 entries) + translated name (`badges` namespace); `size` prop; dimmed
    variant for `earned: false`.
  - Used by `ProfilePage`: achievements section, earned chips first, then unearned with thin gold progress bars +
    "7/10" labels; `queryKey: ['badges','progress']`.
  - Used by `PublicBarPage`: earned-only strip under the bar header; `queryKey: ['badges', userId]`;
    empty/loading/error → renders nothing.
  - The chip takes the whole width it is given, which fills a profile grid cell. A row of chips outside a grid gives
    each one a fixed box: the public strip uses `w-21` (84 px, the profile's cell width). Without it each chip took a
    row of its own (#156).
- `src/components/auctions/` — the auction pages' parts (#215, `.claude/rules/domain/auctions.md`):
  - `AuctionCardView`: a card linked to the auction (the cover or a gavel, the bottles count, the status, the title,
    the price, the bids, the countdown), with an optional `footer`; on `/auctions` and the product page.
    - The bids and the countdown are on lines of their own. Side by side they wrapped and unwrapped as the countdown's
      width changed, and the price above jumped (#239);
  - `LotPhotos`: every photo of every bottle of the lot on the auction page, one large with thumbnails, the large one
    opening `PhotoLightbox` (#237);
  - `AuctionCountdown`: the time left, ticking every second, corrected by the server's clock (`offsetMs`). Its digits are
    tabular and it never breaks, so its width stays the same from one second to the next (#239);
  - `StartAuctionDialog` (from the bottle panel), `EditAuctionDialog` (the seller, before any bid);
  - `ConfirmAction`: a button that asks in an `AlertDialog` before it acts (the cancels, the release);
  - `AuctionDealBox`: the deal's steps for the buyer and the seller on the auction page.
