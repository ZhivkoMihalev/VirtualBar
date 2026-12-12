# 08 — Frontend: the auction page, deals, the bar tag, the product page, the bell

> Depends on: **07** · Read `00-OVERVIEW.md` first.

## `/auction/:id` — `AuctionPage` (public route)
- **Header:** title, seller (avatar, name → their bar, rating summary for a logged-in caller), status.
- **Lot:** every item with cover, name, distillery, quantity; a link to its product page when linked.
- **Price box:** current price (or "Начална цена"), bids count, reserve state ("Резервната цена не е достигната" /
  "… е достигната", nothing without a reserve), a countdown from `EndsAt` corrected by `ServerNow`, and the end time.
- **Bidding** (logged in, not the seller, active):
  - the button **"Наддай +X"**, X being the increment, bidding exactly `NextMinimumBid`;
  - an amount field with "Наддай", refusing below `NextMinimumBid` before sending;
  - a `409 BidTooLow` replaces the auction with the returned one and says "Някой те изпревари — цената вече е Y,
    минимумът е Z"; `AuctionEnded` shows the end. A higher bid that is still valid is simply accepted.
  - A visitor sees "Влез, за да наддаваш" with a login link that returns here.
- **"Следи" / ☆** toggle (logged in, not the seller).
- **History:** amount, time, "Наддаващ N" (or the name for the seller), "ти" on one's own bids, the leader marked.
- **Seller, before bids:** "Редактирай" (the edit dialog: the start form's price fields and title) and "Отмени
  аукциона" with a confirm. **Admin:** "Отмени (админ)" with a confirm.
- **After the end:** sold / unsold / cancelled banner; for the buyer and the seller the deal box:
  - `AwaitingReceipt`: buyer "Получих бутилките" + "Откажи сделката"; seller "Откажи сделката";
  - `Offered` (the next bidder): "Купи за Y" / "Откажи", and the deadline;
  - a pending seller decision: "Предложи на Наддаващ N за Y" / "Върни бутилките в бара", and the deadline;
  - `Completed`, for the buyer, while the lot is not in the bar (overview §11.8): `AddToBarChoice` — "Да добавя ли
    бутилките от лота в бара ти?" with "Добави в бара" and "Не, благодаря"; after "No" only "Добави в бара" stays;
  - an ended deal: "Оцени" through the existing `RateDealDialog`, pointed at the auction rating endpoints.
- Polling: the page refetches every 15 s while active and visible, and every 2 s in the last 2 minutes.

## Elsewhere
- **The bar** (`BarShelf` / `BottleDetailPanel`): a bottle with `AuctionId` shows an "На аукцион" tag linking to the
  auction; the owner's panel hides "Пусни на аукцион" when no bottle is free.
- **Product page:** a section "Аукциони" with `AuctionCard`s when `auctions` is not empty.
- **`ReceiptReminder`:** also asks about auction deals awaiting the buyer's receipt.
- **The bell:** every `Auction…` notification type opens `/auction/:id`; the existing types do not change.
  `AuctionAddToBarOffered` shows `AddToBarChoice` under its text while the lot is not added, as `AddToBarOffered`
  does; it reads the Bidding list (`['auctions', 'bidding']`, its cards carry `Deal`) only while such a notification is
  in the list, and answering marks it read.
- **`AddToBarChoice`** (#218) serves both kinds of deal: it takes the add and skip calls and the question's text, so
  offers and auctions share one component; an auction's answer also invalidates `['auctions']`.
- **Badges:** the two new badges in the profile's badge grid and the bar's strip, with their i18n texts.

## Tests
- Unit: `AuctionPage` (each role's controls, the `409` message, the visitor's login prompt, the reserve states, the
  bar choice for the buyer only), the bell's routing per type and `AuctionAddToBarOffered`'s choice, `AddToBarChoice`
  for an auction deal (the offer cases unchanged), `ReceiptReminder` with an auction deal.
- E2E (`VirtualBar.Web.Tests/e2e/auctions.spec.ts`, slice 09).
