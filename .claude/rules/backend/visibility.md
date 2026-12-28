---
paths:
  - "VirtualBar.Api/Controllers/**"
  - "VirtualBar.Application/DTOs/**"
  - "VirtualBar.HttpTests/Access/**"
  - "VirtualBar.Web/src/pages/**"
  - "**/*Auth*"
---

# Who sees what

Public bars, the catalog and the auctions are open to anyone. Prices, deals and the people in them are not.

| What | A visitor | Any collector | Decided in |
|---|---|---|---|
| A bar, its bottles, their likes, comments and reviews | yes | yes | |
| That a bottle is for sale, and how many | yes | yes | #103 |
| Its asking price and currency | no | yes | #103 |
| The marketplace | no | yes | #100 |
| The listings of a product | only how many | yes | #102 |
| "Купена от" (`AcquiredFromUserId`, `AcquiredFromDisplayName`) | no | yes | #261 |
| The price estimate of a bottle or a product | no | yes | |
| The value of a collection | no | only their own | |
| Deal ratings that show | no | yes | #128 |
| A deal rating still hidden | no | only its rater | #128 |
| Wishes | no | yes, everyone's | #100 |
| An auction: the lot, the prices, the bids | yes | yes | #215 |
| The bidders' names | "Наддаващ N" | "Наддаващ N", the seller the names | #215 |
| An auction's reserve price | only whether it is met | the same, the seller the price | #215 |
| Offers and an auction's deals | no | only the buyer and the seller | |
| Messages, notifications, progress towards badges | no | only their own | |
| Product requests | no | only their own, an admin all | |

- **An admin** sees what any collector sees, plus the admin pages; not the bidders' names or the reserve.
- An email address is in no answer but that to the collector's own login (`AuthUserDto`).
- The details of each row stand in its domain rule.

## How it is hidden
- **The server leaves the value out.** Hiding it only on the page is not enough: the answer can be read without the page.
  - The whole endpoint is for collectors: `[Authorize]`.
  - The endpoint is public and one field is not: the service sets it to null for a caller who is not logged in
    (`BottleService.ForViewer`), or does not read it (`ProductCatalogService`, `AuctionQueries.DetailAsync`). It asks
    `ICurrentUser.IsAuthenticated`. This is no validation, so it does not go into the decorator.
- **Every read that returns the DTO** goes through the same step: a bar and a single bottle both call `ForViewer`.
- **A visitor's page sends no request to an `[Authorize]` endpoint:** `client.ts` answers a `401` by opening `/login`.
  A query for collectors has `enabled: isAuthenticated`. Where the value would stand, the page shows a link to `/login`
  (the price, the listings) or nothing (the ratings, "Купена от").

## Whether an email has an account
- An answer of `/api/auth` does not tell it, by its text or its status: login (#95), registration while
  `Identity:RequireConfirmedEmail` is on (#66), a reset link (#81), "forgot password" and a new confirmation link. The
  details are in `.claude/rules/domain/users.md`.
- Accepted exceptions:
  - an account locked after 5 wrong passwords answers `LockedOut`, so that its owner knows why (#30, #95);
  - with `RequireConfirmedEmail` off, which is for development only, registration answers `409` `EmailTaken`;
  - the time an answer takes can tell it: the owner closed #90 as not planned.

## A new field or endpoint
- **A new field on a public endpoint comes with a decision who sees it.** When the issue does not say, ask the owner.
- An HTTP test reads it as a visitor and as a collector (`BottlePriceTests`, `BoughtFromTests`,
  `.claude/rules/testing/http.md`).
- A new public endpoint goes into `AnonymousEndpoints` in `EndpointAccessTests`.
- It gets a row in the table above.
