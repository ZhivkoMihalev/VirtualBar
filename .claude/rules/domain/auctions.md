---
paths:
  - "**/*Auction*"
  - "**/auction*"
---

# Auctions

A collector auctions a lot of free bottles of their own bar; the highest bidder at the end buys it through an
`AuctionDeal`, which walks the steps of an accepted offer: awaiting receipt, completed or cancelled, rated (#215). The
owner's decisions (2026-12-11) are in the spec. The backend came with PR 1, the pages with PR 2.

## Auction
`BaseEntity` (soft delete). Money is `decimal(18,2)`.
| Property | Type | Notes |
|---|---|---|
| `SellerId` | `Guid` | FK → AppUser (`Restrict`) |
| `Title` | `string` | 1–150 characters (`AuctionLimits.MaxTitleLength`) — see below |
| `Description` | `string?` | At most 2000 characters (`AuctionLimits.MaxDescriptionLength`), trimmed, blank → null |
| `Currency` | `string` | `EUR`, `GBP` or `USD`, stored upper-case (`.claude/rules/domain/currencies.md`) |
| `StartingPrice` | `decimal` | Greater than 0, at most `Auctions:MaxAmount`, whole cents |
| `MinIncrement` | `decimal?` | The seller's own increment; null for the automatic one — see Bidding |
| `ReservePrice` | `decimal?` | Hidden: only the seller sees it; at least the starting price |
| `CurrentPrice` | `decimal?` | Null until the first bid |
| `LeadingBidderId` | `Guid?` | FK → AppUser (`Restrict`): the bidder of the current price |
| `BidsCount` | `int` | Raised in the bid's own update |
| `StartsAt` | `DateTime` | The start, at once |
| `EndsAt` | `DateTime` | Moved by a late bid |
| `Status` | `AuctionStatus` | `Active`, `Cancelled`, `Unsold`, `Sold` (append-only) |
| `EndedAt` | `DateTime?` | Set by the job when it closes the auction |
| `CancelledAt` | `DateTime?` | Cancelled by the seller before any bid, or by an admin |
| `CancelledByAdmin` | `bool` | |
| `EndingSoonSentAt` | `DateTime?` | The ending-soon notice went out; it goes once |
| `TermsAcceptedAt` | `DateTime` | When the seller ticked the legal notice |

- A lot of one entry may go without a title: it takes its bottle's name, cut to 150 characters. A larger lot needs one.
  - A bottle linked to the catalog is named with its brand, as in a sale's notification (#259, `BottleNotificationName`,
    `.claude/rules/domain/bottle-names.md`). A title the seller typed is never changed.
  - The title is stored, so an auction started before #259 keeps the name it got.
- `Sold` means ended with a winner; what happens to the lot after that is the deals' story.
- Indexes: `(Status, EndsAt)` for the job and the list; `(SellerId, Status)` for the running limit and "Selling".

## AuctionItem
No `BaseEntity`: composite PK `(AuctionId, BottleId)`, index on `BottleId` (the bar tag, the product page).
| Property | Type | Notes |
|---|---|---|
| `AuctionId` | `Guid` | FK → Auction (`Restrict`) |
| `BottleId` | `Guid` | FK → Bottle (`Restrict`): the seller's entry |
| `Quantity` | `int` | At least 1: how many bottles of that entry |
| `Position` | `int` | The order the seller gave; the first entry names an untitled lot |

- Items never change after the start.

## AuctionBid
`BaseEntity`; bids are never edited or deleted. Indexes `(AuctionId, Amount)` and `(BidderId, AuctionId)` ("Bidding").
| Property | Type | Notes |
|---|---|---|
| `AuctionId` | `Guid` | FK → Auction (`Restrict`) |
| `BidderId` | `Guid` | FK → AppUser (`Restrict`) |
| `Amount` | `decimal` | |
| `PlacedAt` | `DateTime` | |

## AuctionWatch
No `BaseEntity`: composite PK `(AuctionId, UserId)`, index on `UserId`. Unwatching deletes the row.
| Property | Type | Notes |
|---|---|---|
| `AuctionId` | `Guid` | FK → Auction (`Restrict`) |
| `UserId` | `Guid` | FK → AppUser (`Restrict`) |
| `CreatedAt` | `DateTime` | |

## AuctionDeal
`BaseEntity`. Each buyer the lot is sold or offered to: the winner first, then the next bidders the seller picks.
| Property | Type | Notes |
|---|---|---|
| `AuctionId` | `Guid` | FK → Auction (`Restrict`) |
| `BuyerId` | `Guid` | FK → AppUser (`Restrict`) |
| `Price` | `decimal` | The buyer's highest bid |
| `Status` | `AuctionDealStatus` | `Offered`, `AwaitingReceipt`, `Completed`, `Cancelled`, `Declined`, `Expired` (append-only) |
| `OfferedAt` | `DateTime?` | The seller offered the lot to this next bidder |
| `AnswerDueAt` | `DateTime?` | `OfferedAt` + `Auctions:DecisionHours` |
| `AcceptedAt` | `DateTime?` | The winner at the close, or the next bidder's yes |
| `CompletedAt` | `DateTime?` | The buyer confirmed receipt |
| `BarChoice` | `OfferBarChoice` | The buyer's answer about the bar once `Completed` — see below |
| `CancelledAt` | `DateTime?` | One side cancelled while awaiting receipt |
| `CancelledByBuyer` | `bool` | Starts the next-bidder flow |
| `SellerDecisionDueAt` | `DateTime?` | The seller's deadline after the buyer backed out, or a next bidder said no or let it pass |
| `SellerDecidedAt` | `DateTime?` | The seller (or the job) decided on the deal that waited |

- `Offered` → `AwaitingReceipt` (yes), `Declined` (no) or `Expired` (the job, once `AnswerDueAt` passed).
- `AwaitingReceipt` → `Completed` (the buyer confirms) or `Cancelled` (either side).
- **At most one open deal:** a filtered unique index on `AuctionId` `WHERE [Status] IN (0, 1) AND [IsDeleted] = 0`
  (offered or awaiting receipt). One deal per buyer: unique `(AuctionId, BuyerId)`. Index `(BuyerId, Status)`.
- `BarChoice` reuses `OfferBarChoice` (#218, `.claude/rules/domain/offers.md`): confirming sets `Pending`, the buyer's
  answer `Added` or `Skipped`. The default is `Added`, as on `Offer`.
- **Waiting for the seller is not a status:** `AuctionQueries.DealAwaitingSeller` is the deal whose buyer backed out, or
  a `Declined`/`Expired` one, with a `SellerDecisionDueAt` and no `SellerDecidedAt`. Every decision stamps
  `SellerDecidedAt` before a new deal is made, so an auction has at most one.

## Starting
`AuctionService.StartAsync` behind `AuctionValidationDecorator` (`StartAuctionRequest`).
- The decorator checks, in order: the legal notice (`AcceptLegalNotice`), the currency, the prices, the duration, the
  items (at least one, each quantity ≥ 1, no entry twice, at most `Auctions:MaxBottlesPerLot` bottles), the title and
  the description. Then the bottles: unknown or deleted → `404`, another collector's → `403`, fewer free bottles
  (`Quantity - ReservedQuantity`) than asked → `409` `NoBottleLeft`; a bottle without a live image → `409`
  `PhotoRequired` (#237, `.claude/rules/domain/bottles.md`). Then `Auctions:MaxRunningPerSeller` running auctions →
  `409` `TooManyRunning`.
- One transaction reserves every item through `BottleReservations.ReserveAsync`, in `BottleId` order so two starts
  sharing bottles never deadlock, then saves the auction; a reservation that loses a race rolls the start back (`409`
  `NoBottleLeft`).
- A reserved bottle is off sale and cannot be removed or lowered below the reservation, by the existing guards
  (`.claude/rules/domain/bottles.md`).
- The end is `StartsAt` + `DurationDays` (one of `Auctions:AllowedDurationsDays`, `Auctions:DefaultDurationDays` when
  omitted). `TermsAcceptedAt` is the start.
- After the commit: `AuctionStarted` to the seller's followers, and `AuctionWishListMatch` to every collector whose
  wish a bottle of the lot fulfils (`WishListMatching`, once per collector).

## Editing and cancelling
- Only the seller (`403`), only while it runs without a bid: `409` `AuctionEnded` or `HasBids`. One conditional update
  decides it, so a bid placed in between wins and the edit or cancel changes nothing.
- **Edit** (`EditAuctionRequest`): title, description, starting price, increment and reserve, never the bottles or the
  end. The same bounds as the start.
- **Cancel:** `Cancelled`, the bottles freed, nobody notified.
- **Admin cancel:** an admin (`403` otherwise) cancels a running auction, bids or not: `Cancelled`, `CancelledByAdmin`,
  the bottles freed, and `AuctionCancelled` to the bidders, the watchers and the seller. `409` `AuctionEnded` once
  closed.

## Bidding
`AuctionService.PlaceBidAsync` (`PlaceBidRequest.Amount`).
- **The minimum** (`AuctionPricing.NextMinimumBid`): the starting price before the first bid, then the current price
  plus the increment. The increment is the seller's `MinIncrement`, or `Auctions:DefaultIncrementPercent` of the current
  price rounded up to a whole number, at least 1 (`AuctionPricing.AutomaticIncrement`). No proxy bidding: the amount is
  the new price.
- The decorator: unknown auction `404`; the seller `403`; not running or past `EndsAt` `409` `AuctionEnded`; over
  `Auctions:MaxAmount` or not whole cents `400`; below the minimum `BidTooLow`:
  - `400` while the auction has no bid (below the starting price);
  - `409` once it has one (#234), as a bid that lost the race, and the endpoint adds the auction as it stands: the
    page's form never sends less than the minimum it shows, so such a bid comes from a page another bid made stale.
- **The database decides** (`.claude/rules/backend/concurrency.md`): one conditional update sets the price, the leader
  and `BidsCount + 1` only if the auction runs and the amount clears the minimum against the price the row holds when it
  runs. It locks the row, so parallel bids go one after another, two can never pass the same minimum, and a bid that
  clears it is never refused.
  - An automatic increment cannot be computed in the `WHERE` without `CEILING`, so the update compares the row's price
    with `AuctionPricing.HighestPriceClearedAutomatically`, the highest price the amount clears.
  - The bid row is inserted in the same transaction. 0 rows → `409` `AuctionEnded` or `BidTooLow` with the fresh
    minimum, and the endpoint adds the auction as it stands: `{ error, reason, auction }`.
- **A late bid** moves `EndsAt` to `Auctions:ExtendWindowMinutes` after it when less time was left.
- After the commit: `AuctionFirstBid` to the seller for the first bid, `AuctionOutbid` to the leader it replaced (not
  to a leader raising their own bid).
- `VirtualBar.HttpTests/Flows/AuctionBidConcurrencyTests.cs` sends 20 colliding bids at once on SQL Server.

## Watching
- `PUT` and `DELETE /api/auctions/{id}/watch` are idempotent; a second watch racing the first is caught on the PK.
- The seller cannot watch their own auction (`403`); an unknown auction `404`.
- Watchers get `AuctionEndingSoon` and `AuctionCancelled` and see the auction under "Bidding".

## The job
`AuctionCloseJob` (a `BackgroundService`) runs `IAuctionCloser` on startup and then every `Auctions:JobIntervalSeconds`,
on the app's `TimeProvider`, each step in a scope of its own. A failed step is logged and the next step runs.
`AuctionCloser` has no decorator: it takes no user input. Each step handles at most 100 auctions or deals
(`AuctionCloser.BatchSize`), each by its own conditional update, so two app instances never close one twice; a
failure is logged with its id and the batch goes on.
- **Close** (`CloseEndedAsync`): a running auction past `EndsAt`.
  - With a leader and the reserve met (or none): `Sold`, and an `AuctionDeal` for the leader, `AwaitingReceipt`.
  - Otherwise: `Unsold`, the bottles freed.
  - Then `AuctionWon` to the winner, `AuctionLost` to the other bidders and `AuctionEnded` to the seller.
- **Ending soon** (`SendEndingSoonAsync`): `AuctionEndingSoon` to bidders and watchers once `EndsAt` is within
  `Auctions:EndingSoonMinutes`, once per auction (`EndingSoonSentAt`).
- **Deadlines** (`ExpireDecisionsAsync`): an offered deal past `AnswerDueAt` becomes `Expired`, the seller gets
  `AuctionLotOfferAnswered` and a new deadline; a decision past `SellerDecisionDueAt` frees the bottles and sends the
  seller `AuctionEnded`.
- The job's notifications name the seller as their actor (`CreateBulkAsActorAsync`), since it runs with no current
  user.

## Deals
`AuctionDealService` behind `AuctionDealValidationDecorator`. Unknown deal or auction `404`; a step of the buyer's by
anyone else, or of the seller's by anyone else, `403`; the wrong state `409`. Every step returns the auction's page.
- **Confirm receipt** (the buyer): `Completed`, `CompletedAt`, `BarChoice = Pending`. Each item leaves the seller's bar
  through `BottleTransfer.MoveReservedAsync`, in `BottleId` order; the buyer's copy is saved hidden with
  `AcquiredFromAuctionDealId` and the lot's order in its `CreatedAt`. Then the images are copied, the seller gets
  `AuctionSaleCompleted`, the buyer `AuctionAddToBarOffered` (`CreateSystemAsync`), and the badges are evaluated
  (`OfferAccepted` for both sides, `AuctionSold` for the seller).
- **Add to bar** (the buyer, `Pending` or `Skipped`): `Added`, then every copy goes into the buyer's bar through
  `BottleTransfer.AddToBuyersBarAsync`, joining their entry of the same bottle or restored (#220). After the commit,
  `NewBottleFromFollowing` to the buyer's followers once per lot, about the entry its first bottle went into, and the
  buyer's `BottleAdded` badges. No copy left → `409` and a rollback.
- **Skip** (the buyer, `Pending` only): `Skipped`; adding stays offered, with no deadline.
- **Cancel** (either side, awaiting receipt):
  - by the seller: the bottles are freed, the buyer gets `AuctionDealCancelled`;
  - by the buyer: `CancelledByBuyer`, the bottles stay reserved, the seller gets `AuctionBuyerBackedOut` and
    `Auctions:DecisionHours` to decide.
- **Offer to the next bidder** (the seller, while a deal waits for them): the highest bidder who has had no deal yet
  (`AuctionQueries.NextBidder`), at their highest bid, even below the reserve: a new `Offered` deal, `AnswerDueAt` set,
  and `AuctionLotOffered` to them. `409` when no bidder is left or the decision was made meanwhile.
- **Release** (the seller, while a deal waits): the bottles are freed. Nobody is notified.
- **Accept / decline** (the next bidder): accept only before `AnswerDueAt` → `AwaitingReceipt`; decline → `Declined`
  and a new seller deadline. Either sends the seller `AuctionLotOfferAnswered`.
- A completed or cancelled deal is rated like an offer (`.claude/rules/domain/deal-ratings.md`).

## What each viewer sees
`AuctionQueries` reads every page and list, so they show an auction the same way. The whole picture, for every feature:
`.claude/rules/backend/visibility.md`.
- **Photos (#237):** each item of the lot carries every live image of its bottle (`AuctionItemDto.ImageUrls`), the
  cover first, then by `SortOrder` and `CreatedAt`, and its first as `CoverImageUrl`. The auction's own
  `CoverImageUrl`, on the page and the card, is the cover of the first bottle of the lot that has a photo; null when
  none has (a lot started before #237), and the card then shows a gavel.
- Each item of the lot carries its product's brand (`AuctionItemDto.ProductBrand`, #298), by the rule of
  `.claude/rules/domain/bottle-names.md`.
- Everyone: the lot, the prices, the bids (amount, time, "Наддаващ N" by the order of each bidder's first bid,
  `IsMine`), whether the reserve is met (`ReserveMet`, null without one), `ServerNow` for the countdown.
- Only the seller: `ReservePrice`, the bidders' names, every deal (`Deals`) and the decision waiting
  (`PendingSellerDecision`: deadline, next bidder and their price).
- `Deal`: the viewer's own as a buyer, the latest as the seller, null for anyone else; with the caller's `MyRating` and
  `RatingClosesAt`. `IsLeading`, `IsWatching` and `CanEdit` are false for a visitor.
- The seller's deal ratings in short (`AuctionSellerDto.Rating`), for a logged-in viewer.

## API endpoints (`/api/auctions`)
`AuctionsController` is `[Authorize]`, except the two public reads. A refusal is `{ error }` or `{ error, reason }` with
an `AuctionErrorReasons` value: `NoBottleLeft`, `BidTooLow`, `AuctionEnded`, `TooManyRunning`, `HasBids`,
`PhotoRequired` (the value of `BottleErrorReasons.PhotoRequired`, #237).
- `GET /api/auctions?category=&page=&pageSize=` — `[AllowAnonymous]`; the running auctions, the soonest to end first →
  `PagedResult<AuctionCardDto>` (`HasMore` from `pageSize + 1`). `category` keeps lots with a bottle of it; `page`
  beyond 1000 → `400`; `pageSize` clamped 1–48 (default 24).
- `GET /api/auctions/{id}` — `[AllowAnonymous]`; `AuctionDetailDto` as the caller may see it; `404` unknown.
- `GET /api/auctions/selling` — the caller's auctions, newest first, each card with its deal.
- `GET /api/auctions/bidding` — the auctions the caller bid on or watches: the running ones first, soonest to end, then
  the ended ones, latest first.
- `POST /api/auctions` → `201` with the page. `PUT /api/auctions/{id}` (edit), `POST /api/auctions/{id}/cancel`,
  `POST /api/auctions/{id}/admin-cancel`.
- `POST /api/auctions/{id}/bids` → the page; `409` adds `auction`.
- `PUT /api/auctions/{id}/watch` and `DELETE /api/auctions/{id}/watch` → `200` with no body.
- The seller's decision: `POST /api/auctions/{id}/offer-next`, `POST /api/auctions/{id}/release`.
- The buyer's steps: `POST /api/auctions/deals/{dealId}/confirm-receipt`, `POST /api/auctions/deals/{dealId}/add-to-bar`,
  `POST /api/auctions/deals/{dealId}/skip-add-to-bar`, `POST /api/auctions/deals/{dealId}/accept`,
  `POST /api/auctions/deals/{dealId}/decline`; either side: `POST /api/auctions/deals/{dealId}/cancel`.
- Ratings: `POST /api/auctions/deals/{dealId}/rating` and `PUT /api/auctions/deals/{dealId}/rating`
  (`.claude/rules/domain/deal-ratings.md`).

## Settings
- `Auctions` — `MaxRunningPerSeller` (10, 1–100), `MaxBottlesPerLot` (50, 1–200), `MaxAmount` (1000000, > 0),
  `AllowedDurationsDays` (`[1, 3, 5, 7, 10, 14]`, each 1–30), `DefaultDurationDays` (7, one of the allowed),
  `ExtendWindowMinutes` (2, 1–30), `EndingSoonMinutes` (60, 5–1440), `DecisionHours` (48, 1–168: the seller's and the
  next bidder's deadline), `DefaultIncrementPercent` (5, 1–50), `JobIntervalSeconds` (60, 10–600).
  - Bound to `AuctionOptions` (`IOptions`) and checked at startup (`AuctionOptions.From` + `Validate`,
    `.claude/rules/deploy/settings.md`).
  - The configuration binder appends a configured array to a property's initial one, so `AllowedDurationsDays` starts
    null and `AuctionOptions.Durations` falls back to `AuctionOptions.DefaultAllowedDurationsDays`.

## Frontend
- **`/auctions`** (`AuctionsPage`, public): "Текущи", the running auctions as `AuctionCardView` cards
  (`['auctions', 'list', category]`, paged with "Покажи още"), with the category filter as pills. A logged-in collector
  also gets "Продавам" and "Наддавам" (`['auctions', 'selling']`, `['auctions', 'bidding']`), each card with the step
  its deal is at (`dealStep` in `src/lib/auctions.ts`: "Чака купувача да потвърди получаването", "Добави бутилките в
  бара си", …).
  The tab and the category are kept in the URL (`?tab=&category=`); a visitor always gets "Текущи".
- **Starting** (`StartAuctionDialog`, from the owner's bottle panel, "Пусни на аукцион", shown while a bottle of the
  entry is free and enabled once it has a photo, #237): the lot starts with that bottle; "+ Добави бутилка" adds the
  owner's other free entries that have a photo, each with its quantity. Title, description, currency, starting price,
  increment (empty: the automatic 5 %), hidden reserve, duration, and the legal notice (`auctions.legalNotice`), which
  must be ticked. The form checks the API's bounds before sending (`startAuctionProblem`) and opens the new auction's
  page.
  - The rows and the bottles to add are named with their brand (#298).
  - With one entry the title's placeholder is the name an untitled lot gets, brand included (`withBrand`, #259).
  - The legal notice is a draft the owner approved for PR 2 of #215: it is not legal advice, and a lawyer should read
    it before the platform goes public.
- **`/auction/:id`** (`AuctionPage`, public, lazy-loaded; `['auctions', 'detail', id]`, `auctionQueryKey`):
  - The header: title, status badge, the seller linked to their bar with their deal ratings in short. While `CanEdit`
    (the seller, before any bid) "Редактирай" (`EditAuctionDialog`) and "Отмени аукциона"; an admin, while it runs,
    "Отмени (админ)". Each cancel asks first.
  - Once ended, a banner with the outcome; for a logged-in viewer with a deal, `AuctionDealBox`: the buyer's and the
    seller's steps of the deal (confirm receipt, cancel, accept or decline a lot offered to them, add the lot to the
    bar with `AddToBarChoice`, rate with `DealRatingSection`), and the seller's decision after a buyer backed out
    (offer to the next bidder, or release the bottles).
    - A deal awaiting receipt says whether its buyer won the lot or bought it (#247):
      - the winner reads "Спечели лота за …" (`auctions.buyerAwaiting`), and the seller "<name> спечели лота"
        (`auctions.sellerAwaiting`);
      - a next bidder did not win: they bought the lot at their own highest bid. A deal the seller offered
        (`offeredAt`) reads "Купи лота за …, след като победителят се отказа" (`auctions.buyerAwaitingBought`), and
        the seller "<name> купи лота" (`auctions.sellerAwaitingBought`).
  - The price box comes first in the page, so a phone shows it above the lot: the price, the bids, whether the reserve
    is met (the seller also sees their reserve), the countdown (`AuctionCountdown`, corrected by `ServerNow`), the end
    and the increment, "Водиш" / "Някой те надмина".
  - The bid form (a logged-in collector who is not the seller): a button for the minimum ("Наддай EUR 100" before the
    first bid, "Наддай +10" after) and a field for an amount of one's own. A `409` carries the auction as it stands,
    which the page takes at once; `BidTooLow` then says the new price and minimum (`auctions.outbidBy`), for a bid
    sent from a page another bid made stale too (#234). "Следи" watches the auction.
  - A visitor gets "Влез, за да наддаваш", a link to `/login` that comes back to the auction after the login
    (`.claude/rules/frontend/routing.md`).
  - The lot's photos (`LotPhotos`, #237): every photo of every bottle, in the lot's order, one large with thumbnails
    that bring another up; the large one opens full size (`PhotoLightbox`). A lot without photos has no gallery.
  - The lot (each bottle named with its brand, #298, and linked to its product and distillery) and the bid history, the
    highest first: "Наддаващ N", the bidder's name for the seller, "(ти)" on one's own bids, "води" on the top bid
    while it runs.
  - It reads the auction again every 15 s while it runs, every 2 s in its last two minutes, and not once it has ended
    (`auctionPollInterval`). A step answers with the auction's page, which replaces the cached one, and refreshes the
    lists, the bars, the marketplace, the collection values, the badges and the product pages.
- **Elsewhere:** the NavBar's "АУКЦИОНИ"; the bar's gavel mark and the bottle panel's "На аукцион" link for a bottle in a
  running auction (`.claude/rules/domain/bottles.md`); the product page's running auctions
  (`.claude/rules/domain/catalog.md`); the bell's texts for the 16 auction notifications and its choice to add a won lot
  to the bar; the receipt reminder for won and bought lots, once a session (`.claude/rules/frontend/shared-components.md`).
- Texts: the `auctions` namespace.

## The E2E endpoint
An auction runs at least a day, so the E2E suite ends one with an endpoint of its own (#215).
- `POST /api/e2e/auctions/{id}/end` (`E2eEndpoints.MapE2eEndpoints`, a minimal API, any logged-in user): moves a
  running auction's `EndsAt` a second into the past and runs `IAuctionCloser.CloseEndedAsync`, as the job would:
  `204`, or `404` `{ error }` when no running auction has that id (`IE2eAuctionService`, `E2eAuctionService`, no
  decorator: its one check is its own conditional update). The owner approved this update of `EndsAt` for PR 2.
- It exists only with the setting `E2E:Enabled` (default off), which the E2E workflow and the `api-e2e` launch
  configurations set (`.claude/rules/ci/e2e.md`). `Program.cs` refuses to start with it outside Development, so
  production never has the route.
- Tests: `E2eAuctionServiceTests` (SQLite), `E2eEndpointTests` on the `E2eEnabled` host and `StartupGuardTests` in the
  HTTP tests.

## Not built (later)
- Proxy bidding, "buy now", a scheduled start, editing the bottles of a running lot; feed items for auctions.
- Payments or escrow: payment stays outside the platform, as for offers. The platform only records the seller's
  acknowledgement of the legal notice (`TermsAcceptedAt`); it is not legal advice.

## Related rules
- The reservation, the transfer to the buyer and the bar tag (`BottleDto.AuctionId`, `AcquiredFromAuctionDealId`):
  `.claude/rules/domain/bottles.md`.
- The bar choice and the shared helpers come from offers: `.claude/rules/domain/offers.md`.
- Ratings of an auction deal: `.claude/rules/domain/deal-ratings.md`.
- The 16 auction notification types and `CreateBulkAsActorAsync`: `.claude/rules/domain/notifications.md`.
- `FirstSale`/`FirstPurchase`, `FirstAuctionSold` and `Auctioneer5`: `.claude/rules/domain/badges.md`.
- A sold single-bottle lot feeds the price estimate: `.claude/rules/domain/pricing.md`.
- The wish-list match at the start: `.claude/rules/domain/wish-list.md`.
- Running auctions on the product page: `.claude/rules/domain/catalog.md`.
- The tests: `.claude/rules/testing/backend.md`, `.claude/rules/testing/http.md`.

Design record (the spec, written before the code): `docs/features/auctions/`.
