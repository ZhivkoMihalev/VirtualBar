---
paths:
  - "VirtualBar.Infrastructure/Services/**"
  - "VirtualBar.Infrastructure/Decorators/**"
  - "VirtualBar.Tests/Services/**"
---

# The current time

- **Logic that depends on the time takes a `TimeProvider`:** an end, a deadline, a window, a job's interval. Then a test
  can move the clock (`MutableTimeProvider`) instead of waiting or changing rows.
- **A plain stamp may stay `DateTime.UtcNow`:** `CreatedAt`, `UpdatedAt`, `DeletedAt`, `LikedAt`.
- A class uses one of the two, never both. With a `TimeProvider`, its stamps come from it too:
  `timeProvider.GetUtcNow().UtcDateTime`.
- Never `DateTime.Now`: every time in the database and the API is UTC (`.claude/rules/database/app-db-context.md`).
- `TimeProvider.System` is registered in `DependencyInjection.cs`.
- A helper takes the time as a parameter (`BottleReservations.ReserveAsync`), so it follows its caller's clock.

## In the code today
- With a `TimeProvider`: the auctions' services, decorators and jobs, `ProductCatalogService` and
  `AnthropicDailyCallBudget`.
- Still on `DateTime.UtcNow` although their logic depends on it, among others: the rating window (`OfferService`,
  `BottleService`, `DealRatingService` and its decorator) and the prices (`PriceEstimationService`, `PreWarmWorker`,
  `PriceSnapshotPruneService`). They are not rewritten for this rule; a change to that logic is a good moment.
