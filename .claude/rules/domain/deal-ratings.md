---
paths:
  - "**/*Rating*"
  - "**/rating*"
---

# Deal ratings

Buyer and seller rate each other after a deal (#128), so a collector's past deals are a trust signal on their bar and
next to their listings. The owner's decisions (2026-11-29) are recorded in #128. A deal is an accepted offer or the sale
of an auction's lot (#215, `.claude/rules/domain/auctions.md`): one table, one rule for both.

## DealRating
One side's rating of the other. `BaseEntity` (soft delete).
| Property | Type | Notes |
|---|---|---|
| `OfferId` | `Guid?` | FK → Offer (`Restrict`): the offer of the deal, or null for an auction deal |
| `AuctionDealId` | `Guid?` | FK → AuctionDeal (`Restrict`): the auction deal, or null for an offer (#215) |
| `RaterId` | `Guid` | FK → AppUser (`Restrict`): who gives the rating |
| `RatedUserId` | `Guid` | FK → AppUser (`Restrict`): who receives it |
| `RatedAs` | `DealRole` | The rated collector's side: `Seller` or `Buyer` (append-only enum) |
| `Stars` | `int` | 1 to 5 |
| `Comment` | `string?` | Trimmed, a blank one is null; `nvarchar(500)` |

- **Exactly one deal:** the check constraint `CK_DealRatings_OneDeal` keeps one of `OfferId` and `AuctionDealId` set.
- **One live rating per side per deal:** a filtered unique index on `(OfferId, RaterId)` and one on
  `(AuctionDealId, RaterId)`, each where its column is set and `[IsDeleted] = 0`. The decorator's pre-check is a fast
  path; `DealRatingService.RateAsync` and `RateAuctionDealAsync` map the lost race's `DbUpdateException` to `Conflict`,
  as reviews do.
- An index on `(RatedUserId, IsDeleted)` serves the summaries.
- The buyer rates the seller (`RatedAs = Seller`) and the seller rates the buyer (`RatedAs = Buyer`).

## When a deal can be rated
- **A deal that ended:** the buyer confirmed receipt (`Accepted`, `CompletedAt`) or one side cancelled it (`Cancelled`,
  `CancelledAt`), whoever cancelled (`.claude/rules/domain/offers.md`). A pending, declined, withdrawn or
  awaiting-receipt offer cannot be rated.
  - An auction deal likewise once `Completed` or `Cancelled`; an `Offered`, `Declined` or `Expired` one, or one
    awaiting receipt, cannot.
- **Within the rating window** after that end: `DealRatings:RatingWindowDays` days, 14 by default (see Settings).
  `DealRatingLimits.RatingClosesAt` gives the moment the window closes, or null for an offer that has not ended and for
  one accepted before #130, which has no `CompletedAt`.
- A deal that waits for receipt and that nobody confirms or cancels stays unrated: nothing ends a deal by itself.

## Settings
- `DealRatings` — `RatingWindowDays`: how many days after a deal ends each side may rate it, and when a one-sided
  rating shows at the latest (14 by default, the owner's decision in #128).
  - Bound to `DealRatingOptions` (`IOptions`) and read by the service, the decorator, the offers lists and the
    listings' summaries.
  - `Program.cs` refuses to start with a value outside 1–90 days, or one that is not a number
    (`StartupGuardTests`).
  - A change reaches the deals that ended before it too: with a shorter window, an older deal's window closes at once
    and its one-sided ratings show.

## Shown or hidden
- **A rating is hidden** until the other side has rated the deal too, or its window has closed. Then both show. So
  nobody can answer a bad rating with a bad one.
- **Computed on read**, with no stored flag and no background job: `DealRatingQueries.IsShown` is one expression the
  database filters by, and the same rule decides in memory once compiled, for the ratings, the offers lists and the
  listings alike.
  - The caller passes the time (#265): a service with a `TimeProvider` passes its own, so the auction and product pages
    decide by the same clock as the rest of the page and a test can move it; the others pass `DateTime.UtcNow`.
- **Only its rater sees a hidden rating** (in the offers lists). It counts in no summary, and the rated collector does
  not see it either.
- **It can be changed only while hidden**; once shown it is final. No rating is ever deleted.

## API endpoints
All `[Authorize]`: a visitor gets `401`, so the frontend never asks for ratings without a session.
- `POST /api/offers/{id}/rating` (`RateDealRequest`: `Stars`, `Comment`) → the `DealRatingDto` as its rater sees it.
  - `400` stars outside 1–5, a comment over 500 characters once trimmed, a deal that has not ended, or its rating
    window has closed; `403` neither buyer nor seller; `404` unknown or deleted offer; `409` already rated.
- `PUT /api/offers/{id}/rating` → the changed rating. `400` and `403` as above; `404` unknown offer, or the caller has
  not rated it; `409` the rating already shows.
- `POST` and `PUT /api/auctions/deals/{dealId}/rating` — the same for an auction deal (#215), with the same answers
  (`IDealRatingService.RateAuctionDealAsync` / `UpdateAuctionDealRatingAsync`).
- `GET /api/users/{userId}/ratings?page=&pageSize=` → `UserRatingsDto`: over the shown ratings only, `Average` (one
  decimal, null with none), `Count`, `AsSellerCount`, `AsBuyerCount`, and one page of them newest first (`Items`,
  `HasMore` from `pageSize + 1`).
  - Each `DealRatingDto` says the rater (`RaterDisplayName`, `RaterAvatarUrl`), `RatedAs`, `DealCompleted` (false for a
    cancelled deal) and `IsShown`.
  - And the deal (#215): `Kind` (`DealKind`: `Offer` or `Auction`), `OfferId` or `AuctionDealId` with `AuctionId`, and
    `DealTitle` (the bottle's name, or the auction's title).
  - `page` below 1 reads as 1, beyond 1000 → `400`; `pageSize` clamped 1–50 (default 10); `404` unknown collector.

## Where ratings show
- **The offers lists** (`GET /api/offers/received`, `/sent`): each `OfferDto` carries `RatingClosesAt` and `MyRating`,
  the caller's own rating with `IsShown`.
- **The listings:** `BottleDto.OwnerRating` on the marketplace only, and `ProductListingDto.SellerRating` on the product
  page, as a `RatingSummaryDto` (`Average`, `Count`) over the shown ratings, from `DealRatingQueries.SummariesAsync`.
  Both endpoints are for logged-in collectors only. A seller with no shown rating gets null.
- **Notification:** `DealRated` goes to the rated collector each time the other side rates. It names the bottle
  (`ResourceId` = the offer) but never the stars, since the rating may still be hidden from them.
  - For an auction deal it is `AuctionDealRated`, about the auction (#215).
- **The auction page:** each `AuctionDealDto` carries `RatingClosesAt` and the caller's `MyRating`, as the offers lists
  do (`.claude/rules/domain/auctions.md`); the seller's summary is `AuctionSellerDto.Rating`.

## Frontend
- **"ОФЕРТИ"** (`OffersPage`): a deal that ended shows "Оцени" while its window lasts (`ratings.rateHint` names the last
  day). `RateDealDialog` takes 1–5 stars and a comment of up to 500 characters, and says first that the rating stays
  hidden until that day (`ratings.rateExplanation`), never a number of days, which is a setting.
  - Once rated, the deal shows the stars given, "hidden until <date>, or until … rates you too" (`ratings.hiddenUntil`)
    and "Промени оценката" while hidden, or that it shows and is final (`ratings.shown`).
  - A refusal shows `ratings.errorSave` and reloads the offers and auctions, since the deal may have moved on.
- **The auction page** (#215): the buyer and the seller of an auction deal that ended rate each other the same way, in
  the page's deal box (`DealRatingSection` and `RateDealDialog` over a `RateableDeal`, shared with "ОФЕРТИ").
- **The public bar:** for a logged-in collector, `UserRatingsSummary` under the stats shows "★ 4,8 (12 оценки)",
  which opens the list (role, completed or cancelled, stars, comment, rater, date; "Покажи още"), or "Още няма оценки от
  сделки". A visitor sees nothing and the page sends no ratings request.
- **Next to a seller:** `RatingSummaryBadge` on the marketplace card, in the product page's listings, and in
  `BottleDetailPanel`'s listing section, which reads the seller's ratings through `useUserRatings` (query
  `['ratings', userId]`, shared with the bar) for a logged-in collector only.
- **The bell:** a `DealRated` notification opens "ОФЕРТИ", an `AuctionDealRated` one the auction.
- Rating or changing invalidates `['offers']`, `['auctions']` and `['ratings']`.

## Not built (later)
- Badges for good ratings (e.g. "Trusted seller"): a later issue, once there are ratings to count (decision 5 in #128).
- Disputes or reporting an unfair rating.

## Related rules
- The deal itself, its end and the offers lists: `.claude/rules/domain/offers.md`.
- `DealRated` and `AuctionDealRated`: `.claude/rules/domain/notifications.md`.
- The auction deal, its end and its page: `.claude/rules/domain/auctions.md`.
- The seller's summary on listings: `.claude/rules/domain/bottles.md` (marketplace) and `.claude/rules/domain/catalog.md`
  (product page).
- The components: `.claude/rules/frontend/shared-components.md`.
