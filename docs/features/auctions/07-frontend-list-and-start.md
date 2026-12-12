# 07 — Frontend: the section, the list and the start form

> Depends on: **06** · Read `00-OVERVIEW.md` first.

## Goal
"Аукциони" in the menu, `/auctions` with its three tabs, and starting an auction from one's own bottle.

## Build
1. **Types and API** (`src/types`, `src/api`): the DTOs and requests of slice 02; one function per endpoint of
   slice 06; TanStack Query keys `['auctions', …]`.
2. **`NavBar`**: "Аукциони" (`nav.auctions`) → `/auctions`, for everyone.
3. **`/auctions` — `AuctionsPage`** (public route): tabs
   - **Текущи / Current**: card grid (`AuctionCard`: cover, title, "N бутилки", current price, bids, a countdown),
     category filter, ordered by the end, "Покажи още" paging;
   - **Продавам / Selling** and **Наддавам / Bidding**: logged in only (the tabs are hidden for a visitor); a list of
     the caller's auctions with their state and, for a deal, its next step ("Чака потвърждение", "Реши до …",
     and for the buyer of a received lot not yet in the bar "Добави в бара", slice 08).
   - The tab is in the URL (`/auctions?tab=selling`) so notifications can open it.
4. **Start form — `StartAuctionDialog`**, opened by **"Пусни на аукцион"** in `BottleDetailPanel` for the owner of a
   bottle with a free bottle:
   - the first row is that bottle with a quantity (1 to its free bottles);
   - **"+ Добави бутилка"** / "+ Add bottle" opens a picker of the caller's own bottles with free bottles, not yet in
     the lot; each row has a quantity and a remove button; the total is shown against the 50 limit;
   - title (prefilled with the bottle's name while there is one row; required for more), description, currency,
     starting price, minimum increment (empty = "5 % автоматично"), reserve price (with the hint that it stays hidden),
     duration (1/3/5/7/10/14 days, 7 selected);
   - the legal notice checkbox (`auctions.legalNotice`), required;
   - on success → `/auction/:id`; a `409 NoBottleLeft` or `TooManyRunning` shows its translated reason.
5. **i18n**: a new namespace `auctions` in `bg.json` and `en.json` (parity is enforced by the existing unit test),
   plus `nav.auctions` and the badge names.

## Tests (`VirtualBar.Web.Tests/unit`)
`AuctionsPage` (tabs for a visitor vs a collector, the URL tab), `AuctionCard` (countdown, price fallback to the
starting price), `StartAuctionDialog` (add/remove bottles, the 50 limit, title required with two rows, the checkbox
blocks submit, the reason messages).
