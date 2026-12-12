# 06 — API

> Depends on: **03–05** · Read `00-OVERVIEW.md` first.

## `AuctionsController` (`/api/auctions`, `[Authorize]` unless marked)
| Method | Route | Who | Notes |
|---|---|---|---|
| `GET` | `/api/auctions?category=&page=&pageSize=` | `[AllowAnonymous]` | active auctions |
| `GET` | `/api/auctions/{id}` | `[AllowAnonymous]` | detail; more for the seller, a bidder or the buyer |
| `GET` | `/api/auctions/selling` | collector | |
| `GET` | `/api/auctions/bidding` | collector | |
| `POST` | `/api/auctions` | collector | start → `201` with the detail |
| `PUT` | `/api/auctions/{id}` | seller | edit before bids |
| `POST` | `/api/auctions/{id}/cancel` | seller | before bids |
| `POST` | `/api/auctions/{id}/admin-cancel` | admin | |
| `POST` | `/api/auctions/{id}/bids` | collector | → the fresh detail; `409` carries it too |
| `PUT` | `/api/auctions/{id}/watch` | collector | idempotent |
| `DELETE` | `/api/auctions/{id}/watch` | collector | idempotent |
| `POST` | `/api/auctions/{id}/offer-next` | seller | |
| `POST` | `/api/auctions/{id}/release` | seller | |
| `POST` | `/api/auctions/deals/{dealId}/confirm-receipt` | buyer | |
| `POST` | `/api/auctions/deals/{dealId}/add-to-bar` | buyer | the received lot into the bar (overview §11.8) |
| `POST` | `/api/auctions/deals/{dealId}/skip-add-to-bar` | buyer | "No, thanks" |
| `POST` | `/api/auctions/deals/{dealId}/cancel` | buyer or seller | |
| `POST` | `/api/auctions/deals/{dealId}/accept` | offered bidder | |
| `POST` | `/api/auctions/deals/{dealId}/decline` | offered bidder | |
| `POST` / `PUT` | `/api/auctions/deals/{dealId}/rating` | buyer or seller | as `/api/offers/{id}/rating` |

- `GET /api/products/{id}` carries `Auctions` (slice 05); no new product route.
- Errors: `{ error, reason }` with the reasons of slice 02. A bid's `409` (`BidTooLow` after another bid,
  `AuctionEnded`) body adds `auction` (the fresh `AuctionDetailDto`), so the page updates without a second request.
- Full XML docs on every action, with every status code.

## Wiring
- `AuctionOptions` bound in `DependencyInjection.cs`; the guard in `Program.cs` refuses to start with a value outside
  overview §7.
- `services.AddHostedService<AuctionCloseJob>()` next to `PreWarmRefreshJob`.
- Rate limiting: if the API has a policy for writes, bids use it; otherwise none in this feature.

## Tests (`VirtualBar.HttpTests`, `.claude/rules/testing/http.md`)
- The two anonymous reads added to `AnonymousEndpoints`; every other route `401` without a token.
- `OwnershipTests`: edit, cancel, offer-next and release by another collector → `403`; confirm, add-to-bar and
  skip-add-to-bar by the seller → `403`.
- Status codes and JSON shape of start, bid (`201`/`200`, `400 BidTooLow`, `409 BidTooLow` with `auction`), and the
  startup guard (`StartupGuardTests`) for each setting.
- **Parallel bids** (`AuctionBidConcurrencyTests`): 20 bids at once from several collectors on SQL Server; the
  invariants of slice 03 hold. Run it several times while writing it; it must never be flaky.
