# 09 — E2E, HTTP tests and documentation

> Depends on: **01–08** · Read `00-OVERVIEW.md` first.

## E2E — `VirtualBar.Web.Tests/e2e/auctions.spec.ts`
The time-dependent steps cannot wait days: the spec starts a 1-day auction and then closes it through a
**test-only** path. Pick one and note it here before writing the spec:
- an `Auctions:AllowedDurationsDays` override for the E2E stack that admits very short durations is **not** allowed
  (the guard is 1–30 days); instead
- an E2E-only setting that the CI stack sets and Production never does, letting the job treat `EndsAt` as now —
  to be agreed with the owner in the PR of slice 09.
Flows:
1. A seller starts an auction of two bottles; a visitor sees it on `/auctions` and on `/auction/:id` without bid
   controls.
2. Two collectors bid (button and own amount); the leader and the pseudonyms show; the outbid collector's bell shows
   `AuctionOutbid`.
3. The auction closes; the winner confirms receipt and the lot is not in their bar yet; they choose "Добави в бара";
   both bottles are in the winner's bar; "Оцени" works.
4. At 1280 px and 375 px.
The PR carries the `e2e` label (`e2e-label.md`), added after opening it.

## HTTP tests
Slice 06's list, run against SQL Server (`.claude/rules/testing/http.md`).

## Documentation (the `document-repository` skill)
- New `.claude/rules/domain/auctions.md` with `paths` (`"**/*Auction*"`, `"**/auction*"`): the entities, the
  statuses, the flow, the endpoints, the settings, the frontend, Related rules, and the design record line naming
  this folder.
- Related rules both ways: `offers.md` (the shared `BottleTransfer`, `OfferBarChoice` and the add-to-bar choice),
  `bottles.md` (`AuctionId`, `AcquiredFromAuctionDealId`, the reservation, the hidden copies), `deal-ratings.md`
  (auction deals), `notifications.md` (the new types), `badges.md` (the two badges, the counts), `pricing.md`
  (single-bottle lots), `wish-list.md` (the shared matching), `catalog.md` (the product page section),
  `frontend/routing.md` (`/auctions`, `/auction/:id`),
  `frontend/shared-components.md` (`AddToBarChoice` for auction deals, the bell's `AuctionAddToBarOffered`).
- `CLAUDE.md`: a bullet in "What is VirtualBar", `auctions.md` in the `domain/` index line.
- This overview's Status line names `auctions.md` once the feature is built.
