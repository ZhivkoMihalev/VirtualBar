# Auctions (Аукциони) — OVERVIEW & SHARED CONTEXT

> **Status:** built (#215): the backend in PR 1 (slices 1–6), the pages, the E2E spec and its test endpoint in PR 2
> (slices 7–9). The code as it is now is described in `.claude/rules/domain/auctions.md`; where the two differ, that
> file is right.

> **Read this first, before any slice.** Single source of truth for the decisions, the data model, the conventions and
> the risks. Each `NN-*.md` slice assumes you read this. Format mirrors `docs/features/product-page/`.

> **Approach — an auction is a lot, and its sale is a deal like an offer's.** A collector puts one or more free bottles
> into a lot; they are reserved at once with the `ReservedQuantity` of #130, so every existing guard (no delete, no
> listing, no lower quantity) holds without new code. Bids raise one current price. When the auction ends, the lot
> goes to a buyer through an `AuctionDeal`, which walks the same steps as an accepted offer: awaiting receipt →
> completed or cancelled → rated. As for an offer since #218, the received bottles enter the buyer's bar only when the
> buyer chooses to add them.

---

## 1. Goal
- A collector starts an auction for one bottle or a whole collection, and the market sets the price.
- Anyone sees the auctions; logged-in collectors bid, watch, win, confirm receipt, add the lot to their bar and rate
  the deal.
- A buyer who backs out does not end the sale: the seller may offer the lot to the next bidders in turn.

## 2. The owner's decisions (2026-12-11, #215)
1. **A lot.** Any collector auctions free bottles of their own bar: one or more entries, any number of each, up to
   **50 bottles** in all. The form starts with one bottle and adds more with **"+ Добави бутилка"** ("+ Add bottle").
   A single-bottle lot is titled by its bottle's name by default; a larger one by the seller.
2. **Price.** Starting price > 0, in one supported currency (`.claude/rules/domain/currencies.md`). Minimum increment
   set by the seller, by default 5 % of the current price rounded up to a whole number, at least 1. Optional **hidden
   reserve price**: buyers see only whether it is met; below it nobody wins. No "buy now".
3. **Bidding.** A button that bids exactly the increment, and a field for any amount ≥ current price + increment. The
   amount becomes the current price at once: **no proxy bidding**. The first bid may equal the starting price.
4. **Time.** 1, 3, 5, 7, 10 or 14 days (default 7), starting at once. A bid in the last **2 minutes** moves the end to
   2 minutes after it. A job closes ended auctions every minute; a bid after `EndsAt` is refused before the job runs.
5. **Changes.** Before the first bid the seller may cancel, or edit title, description, starting price, increment and
   reserve (not the bottles, not the end). After it, nothing; an **admin** may still cancel, and the bidders are told.
   Bids are binding. The seller cannot bid on their own auction.
6. **The end.** A winner → an `AuctionDeal` awaiting receipt. No bid, or reserve not met → unsold, bottles freed.
   The seller cancelling the deal frees the bottles. A received lot enters the buyer's bar only when the buyer adds it
   (§11.8).
7. **The buyer backs out** (cancels while awaiting receipt): the seller has **48 hours** to offer the lot to the next
   bidder at that bidder's highest bid (even below the reserve); that bidder has **48 hours** to accept. A no or a
   passed deadline moves on in bid order, each bidder once; the seller's no or passed deadline frees the bottles.
8. **Visibility.** Auctions are public (`[AllowAnonymous]` reads). Bid history shows amount and time with pseudonyms
   "Наддаващ N" (N = order of the bidder's first bid); the seller sees real names; a bidder sees their own bids and
   whether they lead. Only a logged-in collector bids (login already requires a confirmed email,
   `.claude/rules/domain/users.md`).
9. **Notifications** — §5.
10. **Frontend** — its own section: `/auctions` (tabs Current / Selling / Bidding), `/auction/:id`, "Пусни на
    аукцион" from one's own bottle, an "На аукцион" tag in the bar, running auctions on the product page. The
    marketplace and the offers page do not change.
11. **Badges and price.** Completed auction deals count in `SalesAccepted` / `PurchasesAccepted`. New badges
    `FirstAuctionSold` ("Първи аукцион", 1) and `Auctioneer5` ("Аукционер", 5). Only a lot of exactly one bottle feeds
    the internal price estimate.
12. **Limits.** 10 running auctions per seller, 50 bottles per lot, amounts ≤ 1 000 000. A bid race has one winner;
    the loser gets the new price. The start form requires ticking the legal notice (§7).

## 3. Data model (slice 01)
All new entities derive from `BaseEntity` unless said otherwise; all FKs `DeleteBehavior.Restrict`; money
`decimal(18,2)`; every enum below is **append-only**, stored as int.

### Auction
| Property | Type | Notes |
|---|---|---|
| `SellerId` | `Guid` | FK → AppUser |
| `Title` | `string` | 1–150 chars |
| `Description` | `string?` | ≤ 2000 chars, trimmed, blank → null |
| `Currency` | `string` | `EUR`/`GBP`/`USD`, upper-case |
| `StartingPrice` | `decimal` | > 0, ≤ max amount |
| `MinIncrement` | `decimal?` | null = the 5 % default |
| `ReservePrice` | `decimal?` | hidden from everyone but the seller |
| `CurrentPrice` | `decimal?` | null until the first bid |
| `LeadingBidderId` | `Guid?` | FK → AppUser; the bidder of the current price |
| `BidsCount` | `int` | kept with the current price in the bid's update |
| `StartsAt` | `DateTime` | UTC |
| `EndsAt` | `DateTime` | UTC; moved by late bids |
| `Status` | `AuctionStatus` | see below |
| `EndedAt` | `DateTime?` | set by the job when it closes the auction |
| `CancelledAt` | `DateTime?` | by the seller before bids, or by an admin |
| `CancelledByAdmin` | `bool` | |
| `EndingSoonSentAt` | `DateTime?` | the 1-hour notice went out (sent once) |
| `TermsAcceptedAt` | `DateTime` | when the seller ticked the legal notice |

**`AuctionStatus`:** `Active`, `Cancelled`, `Unsold`, `Sold`.
- `Sold` means "ended with a winner"; what happens to the lot after that is the deals' story (`AuctionDeal`).
- Indexes: `(Status, EndsAt)` for the job and the list; `(SellerId, Status)` for the 10-running limit and "Selling".

### AuctionItem
| Property | Type | Notes |
|---|---|---|
| `AuctionId` | `Guid` | FK → Auction |
| `BottleId` | `Guid` | FK → Bottle (the seller's entry) |
| `Quantity` | `int` | ≥ 1; how many bottles of that entry |

- Unique `(AuctionId, BottleId)`; index on `BottleId` (the bar tag, the product page).
- No `BaseEntity`: items never change after the start; they live and die with the auction.

### AuctionBid
| Property | Type | Notes |
|---|---|---|
| `AuctionId` | `Guid` | FK → Auction |
| `BidderId` | `Guid` | FK → AppUser |
| `Amount` | `decimal` | |
| `PlacedAt` | `DateTime` | UTC |

- Index `(AuctionId, Amount)`; index `(BidderId, AuctionId)` for "Bidding". Bids are never edited or deleted.

### AuctionWatch
Composite PK `(AuctionId, UserId)`, `CreatedAt`; no `BaseEntity` (mirror `BottleLike`). A bidder needs no watch row to
get the 1-hour notice.

### AuctionDeal
Each buyer the lot is offered or sold to: the winner first, then the next bidders the seller picks.
| Property | Type | Notes |
|---|---|---|
| `AuctionId` | `Guid` | FK → Auction |
| `BuyerId` | `Guid` | FK → AppUser |
| `Price` | `decimal` | the buyer's highest bid |
| `Status` | `AuctionDealStatus` | see below |
| `OfferedAt` | `DateTime?` | a next bidder was offered the lot |
| `AnswerDueAt` | `DateTime?` | `OfferedAt` + 48 h |
| `AcceptedAt` | `DateTime?` | the winner at the end, or the next bidder's yes |
| `CompletedAt` | `DateTime?` | the buyer confirmed receipt |
| `BarChoice` | `OfferBarChoice` | the buyer's answer about the bar once `Completed` (§11.8) — see below |
| `CancelledAt` | `DateTime?` | one side cancelled while awaiting receipt |
| `CancelledByBuyer` | `bool` | starts the next-bidder flow |
| `SellerDecisionDueAt` | `DateTime?` | the buyer cancelled: `CancelledAt` + 48 h |
| `SellerDecidedAt` | `DateTime?` | the seller offered the next bidder, or released the lot |

**`AuctionDealStatus`:** `Offered`, `AwaitingReceipt`, `Completed`, `Cancelled`, `Declined`, `Expired`.
- `Offered` → `AwaitingReceipt` (yes), `Declined` (no) or `Expired` (48 h passed).
- `AwaitingReceipt` → `Completed` (buyer confirms) or `Cancelled` (either side).
- At most one deal of an auction is `Offered` or `AwaitingReceipt`: a filtered unique index on `AuctionId`
  `WHERE Status IN (0, 1) AND IsDeleted = 0`. One deal per buyer per auction: unique `(AuctionId, BuyerId)`.
- **`BarChoice`** reuses `OfferBarChoice` of #218 (`Added`, `Pending`, `Skipped`, `.claude/rules/domain/offers.md`); no
  enum of its own. It means something only for a `Completed` deal: `ConfirmReceiptAsync` sets `Pending`, the buyer's
  answer `Added` or `Skipped`. Its default is `Added` (0), as on `Offer`.
- "Waiting for the seller" is not a status: it is the last deal with `CancelledByBuyer` and a null `SellerDecidedAt`,
  or the last deal `Declined`/`Expired` with a null `SellerDecidedAt`. Each decision stamps `SellerDecidedAt` on the
  deal that led to it.

### Changes to existing entities
- **`DealRating`:** `OfferId` becomes `Guid?`; new `AuctionDealId` `Guid?` (FK → AuctionDeal); a check constraint
  "exactly one of the two"; a second filtered unique index `(AuctionDealId, RaterId)`. Making a column nullable is
  not destructive, so no `db-destructive-approved` label.
- **`Bottle`:** new `AcquiredFromAuctionDealId` `Guid?` (FK → AuctionDeal), as `AcquiredFromOfferId`. The buyer's copies
  are saved soft-deleted and found by this column when the buyer adds the lot (§11.8): restored, or left hidden as the
  record of the purchase when they join a matching entry (#220).
- **`NotificationType`:** append the members of §5.
- **`BadgeType`:** append `FirstAuctionSold`, `Auctioneer5`. **`BadgeTrigger`:** append `AuctionSold`.
  **`BadgeCountKind`:** append `AuctionsSold`.

## 4. Behaviour at a glance
```
start ─▶ Auction Active, items reserved (ReservedQuantity += Quantity)
  │ bids: UPDATE Auctions SET CurrentPrice, LeadingBidderId, BidsCount+1, EndsAt=max(EndsAt, now+2m)
  │       WHERE Id=@id AND Status=Active AND EndsAt>now AND @amount >= minimum(row's CurrentPrice)
  │       + INSERT AuctionBid, one transaction             (0 rows → 409 with the fresh price and minimum)
  ├─ seller cancels (no bids) / admin cancels ─▶ Cancelled, bottles freed
  ▼ job: EndsAt ≤ now
  ├─ no bid, or reserve not met ─▶ Unsold, bottles freed
  └─ winner ─▶ Sold + AuctionDeal(winner, AwaitingReceipt)
                 ├─ buyer confirms ─▶ Completed: the bottles leave the seller's bar, ratings open; the buyer's
                 │     copies wait hidden and the buyer is asked (§11.8):
                 │     ├─ add to bar ─▶ each bottle joins the buyer's matching entry (#220) or appears as a new one
                 │     └─ no, thanks ─▶ Skipped; "add to bar" stays offered, with no deadline
                 ├─ seller cancels ─▶ Cancelled: bottles freed, ratings open
                 └─ buyer cancels ─▶ Cancelled (CancelledByBuyer), ratings open; seller has 48 h:
                       ├─ offer next bidder ─▶ AuctionDeal(next, Offered, 48 h)
                       │     ├─ yes ─▶ AwaitingReceipt (same three ways out)
                       │     └─ no / 48 h ─▶ Declined / Expired → seller decides again (48 h)
                       └─ release / 48 h / no bidder left ─▶ bottles freed
```

## 5. Notifications (append to `NotificationType`, `ResourceId` = the auction)
Owner's decision (2026-12-11): **auction notifications have types of their own**, never an existing type with an
auction id, so the type alone tells the bell where to go: no new column, no lookup, no existing notification changes.
| Type | To | When | Actor |
|---|---|---|---|
| `AuctionStarted` | the seller's followers | an auction starts | seller |
| `AuctionWishListMatch` | collectors whose wish matches an item | an auction starts | seller |
| `AuctionFirstBid` | seller | the first bid | bidder |
| `AuctionOutbid` | the previous leader | someone bids over them | the new bidder |
| `AuctionEndingSoon` | bidders + watchers | 1 hour before `EndsAt`, once | seller |
| `AuctionWon` | winner | ended with them winning | seller |
| `AuctionLost` | the other bidders | ended, sold or unsold | seller |
| `AuctionEnded` | seller | ended, sold or unsold; a lot back in the bar | seller |
| `AuctionCancelled` | bidders + watchers | an admin cancelled it | the admin |
| `AuctionBuyerBackedOut` | seller | the buyer cancelled; decide in 48 h | the buyer |
| `AuctionLotOffered` | the next bidder | the seller offers them the lot; answer in 48 h | seller |
| `AuctionLotOfferAnswered` | seller | the next bidder said yes or no, or let it expire | that bidder |
| `AuctionSaleCompleted` | seller | the buyer confirmed receipt | the buyer |
| `AuctionAddToBarOffered` | the buyer | they confirmed receipt: add the lot to the bar? | the buyer (recipient) |
| `AuctionDealCancelled` | the other side | a deal awaiting receipt was cancelled | who cancelled |
| `AuctionDealRated` | the rated side | as `DealRated` for offers | the rater |

- `Notification.ActorId` is required: the "Actor" column says who it is. The job's notifications name the seller,
  whose auction it is.
- `AuctionAddToBarOffered` is the auction's `AddToBarOffered` (#218): sent with `CreateSystemAsync`, so its actor is
  the buyer it goes to.
- `NewBottleFromFollowing` goes to the buyer's followers when the buyer adds the lot to their bar, once per lot, as
  after an offer since #218 (`ResourceId` = the entry the lot's first bottle went into, joined or new). Confirming
  receipt alone sends it to no one.

## 6. What already exists (reuse, don't rebuild)
- **The reservation** (`Bottle.ReservedQuantity`, `.claude/rules/domain/bottles.md`) and its guards.
- **`OfferService`**: the conditional-update style, the reserve claim on the bottle row
  (`WHERE Quantity - ReservedQuantity >= n`), and `ConfirmReceiptAsync`'s copy of a bottle to the buyer (fields,
  `ProductBarcodeRecorder`, the image copy). Both move into shared helpers in **PR 0**, before any auction code:
  - **`BottleReservations`**: reserve n bottles of an entry (the conditional update, unlisting what it reserves as
    the accept does) and free n of them;
  - **`BottleTransfer`**: move n bottles of an entry to a buyer (the seller's entry shrinks or is soft-deleted, the
    buyer's copy, the barcode, and the image copy after the commit).
  - `OfferService` switches to them with no change of behaviour; the existing offer tests pass unchanged, which is
    the proof. Never a second copy of the field list.
- **The bar choice of #218**: `OfferBarChoice`, and `OfferService.AddToBarAsync` / `SkipAddToBarAsync` (the conditional
  update, the hidden copy restored with `CreatedAt` = now, then the followers and `BottleAdded`) as the template for the
  auction deal's (slice 04).
- **The joining of #220**: the `BottleTransfer` step that puts a hidden copy into the buyer's bar, joining their
  matching entry (same product, vintage and condition) or restoring the copy. Auctions call it for each bottle of the
  lot; never a second copy of the match.
- **`DealRatingService` / `DealRatingQueries`**: the window and the shown/hidden rule; they learn the auction deal.
- **`NotificationService.CreateBulkAsync`**, **`WishListService`**'s matching (the query behind `WishListMatch` in
  `BottleService`), **`BadgeService.EvaluateAsync`**, **`InternalMarketPriceProvider`**.
- **`PreWarmRefreshJob`** — the template for a `BackgroundService` with a scoped worker (`PreWarmWorker`).
- **`DealRatingOptions`** + its guard in `Program.cs` — the template for `AuctionOptions`.
- Frontend: `OffersPage` (deal actions), `RateDealDialog`, `ReceiptReminder`, `AddToBarChoice` (#218),
  `MarketplacePage` cards, `NavBar`, `BottleDetailPanel`, `ProductPage`, the shadcn primitives in `components/ui/`,
  TanStack Query conventions.

## 7. Settings — `Auctions` section, `AuctionOptions`
| Setting | Default | Guard at startup |
|---|---|---|
| `MaxRunningPerSeller` | 10 | 1–100 |
| `MaxBottlesPerLot` | 50 | 1–200 |
| `MaxAmount` | 1000000 | > 0 |
| `AllowedDurationsDays` | `[1,3,5,7,10,14]` | non-empty, each 1–30 |
| `DefaultDurationDays` | 7 | one of the allowed |
| `ExtendWindowMinutes` | 2 | 1–30 (a bid within it extends the end by the same) |
| `EndingSoonMinutes` | 60 | 5–1440 |
| `DecisionHours` | 48 | 1–168 (both the seller's and the next bidder's deadline) |
| `DefaultIncrementPercent` | 5 | 1–50 |
| `JobIntervalSeconds` | 60 | 10–600 |

The legal notice is the i18n text `auctions.legalNotice`; the request carries `AcceptLegalNotice: true` and the auction
stores `TermsAcceptedAt`.

## 8. Backend conventions (CLAUDE.md — follow exactly)
- `Result<T>` + typed factories; `AuctionValidationDecorator` owns every guard and
  `ThrowIfCancellationRequested()`; `AuctionService` is pure; DI in `DependencyInjection.cs`.
- Every state change is an atomic conditional update (`ExecuteUpdateAsync … WHERE Status = …`): the loser of a race
  gets `409` and sends no notification. Tests for those paths use SQLite in-memory, as `OfferServiceTests`.
- **Never query other auctions or deals inside a transaction that holds a bottle or auction row** — the deadlock of
  offers (`.claude/rules/domain/offers.md`).
- All times UTC (`.claude/rules/database/app-db-context.md`). `cancellationToken` everywhere; full XML docs.
- The anonymous reads are `[AllowAnonymous]` and listed in `AnonymousEndpoints`
  (`VirtualBar.HttpTests/Access/EndpointAccessTests.cs`).

## 9. Risks
- **Bid races** — a bid is one atomic transaction whose `UPDATE` checks the minimum against the row's committed price
  under an exclusive row lock (slice 03), so parallel bids are applied one after another and never conflict; proven
  on SQL Server by the parallel HTTP test.
- **The job runs twice** (two app instances) — every transition is conditional, so the second run changes nothing and
  sends nothing.
- **Reserving many bottles at the start** — one conditional update per item inside one transaction, items ordered by
  `BottleId` so two starts sharing bottles lock in the same order; any 0-row update rolls the start back with `409`
  (`NoBottleLeft`).
- **A seller who never answers** — the 48-hour deadline frees the bottles; nothing waits forever except a deal
  awaiting receipt, which is the offers' rule too.
- **Clock skew between client and server** — the page counts down from the server's `EndsAt` and `serverNow`
  returned with every read; a refusal returns the fresh auction.
- **Legal** — the platform only records the seller's acknowledgement; this is not legal advice. Note it in the PR.

## 10. Parked (not in this feature)
- Proxy (maximum) bidding; "buy now"; a scheduled start; editing the bottles of a running lot.
- E-mail notifications (the app has no SMTP in Docker by default); push notifications.
- Payments or escrow — payment stays outside the platform, as for offers.
- Splitting a lot's price per bottle for the price estimate.
- Adding only some bottles of a received lot: the buyer adds the whole lot or none (§11.8) and removes a bottle from the
  bar afterwards like any other.
- Feed items for auctions.

## 11. Backend decisions (the owner's, 2026-12-11, second round)
1. **The sale is a table of its own, `AuctionDeal`**, not an `Offer`: a lot holds many bottles and has states offers
   do not. Offers do not change; what both share goes into the PR 0 helpers.
2. **`DealRating` points at an offer or an auction deal**: two nullable FKs and a check constraint that exactly one
   is set, so the hidden/shown rule, the window and the summaries stay one code over one table.
3. **Bids are decided by the database against the current price, atomically** (slice 03): no version number, no
   `SeenVersion`; a valid higher bid is never refused because another arrived first, and two bids can never both
   pass the same minimum.
4. **One `BackgroundService`** (`AuctionCloseJob`), no scheduling library: a bid after `EndsAt` is refused at once by
   the `WHERE`, so a close up to a minute late changes nothing a buyer sees.
5. **Three services**: `AuctionService` and `AuctionDealService`, each with its validation decorator, and
   `AuctionCloser`, called only by the job, which takes no user input and so has no decorator; it handles each auction
   on its own and logs a failure without stopping the others. Shared code with offers goes into the PR 0 helpers.
6. **Notifications of their own** (§5), with the actor of each.
7. **Three PRs** — §12. Nothing half-done reaches `master`, since testing happens there and then ships to Azure.
8. **A received lot enters the buyer's bar only when the buyer adds it** (comment on #215, 2026-12-11, as #218 does for
   offers): confirming receipt completes the deal and takes the bottles out of the seller's bar, but the buyer's copies
   are saved hidden (soft-deleted) and the buyer gets `AuctionAddToBarOffered`. One answer covers the whole lot:
   "Добави в бара" adds every bottle at once; "Не, благодаря" can still be changed to adding; there is no deadline
   (slice 04).
   - **A bottle the buyer already has joins that entry** (owner's decision of 2026-12-12, #220, the same for offers):
     its `Quantity` grows by the item's quantity instead of a second entry appearing. The same bottle is a live entry
     of the buyer's with the same catalog product, vintage and condition; a bottle not linked to the catalog is always
     added as its own entry. A joined entry shows no "Купена от <seller>".

## 12. Slice index, dependencies & order
| Slice | Doc | Depends on | PR |
|---|---|---|---|
| 0 | `BottleReservations` + `BottleTransfer` extracted from `OfferService` (§6) | — | 0 |
| 1 | `01-domain-migration.md` | PR 0, #218 and #220 merged | 1 |
| 2 | `02-contracts-dtos.md` | 1 | 1 |
| 3 | `03-auction-service.md` (start, edit, cancel, bid, watch, reads) | 2 | 1 |
| 4 | `04-deals-and-job.md` (close, deals, next bidder, receipt, `AuctionCloseJob`) | 3 | 1 |
| 5 | `05-integrations.md` (notifications, wish list, badges, price, ratings, bottle tag) | 4 | 1 |
| 6 | `06-api.md` | 3–5 | 1 |
| 7 | `07-frontend-list-and-start.md` | 6 | 2 |
| 8 | `08-frontend-auction-page.md` | 7 | 2 |
| 9 | `09-tests-and-docs.md` (HTTP, E2E, the rule file) | 1–8 | 1 and 2 |

**PRs:**
- **PR 0** — the two helpers, `OfferService` on them, no behaviour change; the offer tests unchanged and green.
- **PR 1** — the whole backend, slices 1–6 with their tests and the HTTP tests, one commit per slice so it reads in
  order. An auction works end to end through the API; nothing waits for a later PR.
- **PR 2** — the frontend, slices 7–8, the E2E spec and the documentation; the `e2e` label after opening.

Unlike earlier features, each backend slice carries its own tests: the deal logic is too large to test at the end.

## 13. Verification protocol (REQUIRED)
- Backend: `dotnet build` → 0 errors, no new warnings; `dotnet test VirtualBar.Tests` → `Failed: 0` with 100 % branch
  coverage on every new service, decorator and job method; `dotnet test VirtualBar.HttpTests` → `Failed: 0`.
- Frontend: `npm run lint` → 0 problems; `npm test` → 0 failed; `npm run build` clean; click through in bg and en,
  logged in and out, at desktop and 375 px.
- Issue status: `status: In Progress` when PR 0 starts, `status: Ready For Testing` when PR 2 is open; PRs say
  `Part of #215`.
