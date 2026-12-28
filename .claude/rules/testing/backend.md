---
paths:
  - "VirtualBar.Tests/**"
---

# Testing Conventions (`VirtualBar.Tests`)

## Folders
- `Services/`: xUnit unit tests (one file per service)
- `Integration/`: cross-service flow tests (real service graph, no mocks)
- `Persistence/`: EF model conventions (UTC DateTime round-trip), how a failed connection open is logged (#194)
- `Api/`: API helpers (ResultExtensions: status code + error body), `GlobalExceptionMiddleware` (a disconnected client
  is not an error, #150) + controller tests

## Service tests
- One test class per service: `<ServiceName>Tests` in `VirtualBar.Tests/Services/`.
- Method naming: `<MethodName>_When<Condition>_<ExpectedOutcome>`.
- Each test creates an isolated InMemory DB: `Guid.NewGuid().ToString()` as the DB name.
- Use **EF Core InMemory** by default. Switch to **SQLite in-memory** only when:
  - the method calls `ExecuteUpdateAsync` / `ExecuteDeleteAsync`, or
  - the test must surface a **unique-index or duplicate-PK violation as `DbUpdateException`**: InMemory doesn't enforce
    secondary unique indexes and throws `ArgumentException`, not `DbUpdateException`, for PK duplicates (e.g. the
    `BottleReview` duplicate-race and `BadgeService` PK-race tests).
- Mock only:
  - `ICurrentUser`;
  - the trigger services `INotificationService`, `IBadgeService` and `IProductRequestService`;
  - what lies outside the process: `IEmailService`, `IWebHostEnvironment` and `IFormFile` for uploads, and the Identity
    plumbing `AuthServiceTests` needs to build its managers.
- Never mock `AppDbContext`.
  - A test of what a decorator does when EF itself throws makes EF throw instead: an `IQueryExpressionInterceptor`
    that throws on query compilation, with `EnableServiceProviderCaching(false)` so the context compiles its own
    queries (`ProductLookupServiceTests.CreateFailingDbContext`).
  - A row another user changes between two steps of a method: a `DbCommandInterceptor` that changes it just before the
    method's own update runs (`WithdrawBeforeUpdateInterceptor` in `OfferServiceTests`).
- Services that depend on `INotificationService` / `IBadgeService` / `IProductRequestService` receive `Mock.Of<T>()` in
  their `CreateXxxService` helper (optional parameters with defaults).
- Pass `CancellationToken.None` as the `cancellationToken` argument.
- Seed helpers are `private static` methods in the test class: `SeedUser`, `SeedBottle`, `SeedComment`, etc.
- Cover every branch: every `if`, every `switch` arm, every `?.`, `??`, `&&`, `||`.

## Integration tests (`VirtualBar.Tests/Integration/`)
- The deliberate exception to the mocking rule above.
- A flow that spans services (trigger service → notification → badge) can only be proven end to end by wiring the
  **real** collaborators. So these classes assemble the service graph exactly as `DependencyInjection.cs` does: real
  `NotificationService` and `BadgeService` behind their decorators, one graph per acting user (a request scope), only
  `ICurrentUser` mocked.
- Do NOT "fix" them back to `Mock.Of<T>()`: mocks would hide the very chain under test.
- They complement the per-service classes, never replace them — branch coverage still belongs in `Services/`.
- Because the badge engine swallows and logs its own exceptions, these tests also assert `ILogger<BadgeService>` logged
  no error, so a silent failure cannot pass as success.
- Existing files: `ProductRequestApprovalFlowTests` (approve → requester notified + `FirstCatalogProduct` awarded) and
  `OfferDealFlowTests` (offer → accept → confirm receipt or cancel, on SQLite: the bottle moves, both sides are notified,
  the deal badges are awarded, #130; the bottle waits hidden until the buyer adds it, which notifies their followers
  and awards `FirstBottle`, #218; a bottle the buyer already has joins that entry, #220), and `ReviewBadgeFlowTests`
  (review → `FirstReview` awarded + `BadgeEarned`, own bottles included, never twice, #125).
  - `AuctionFlowTests` (#215, SQLite): start → bid → close → confirm receipt → add to bar → rate, with the real
    notification and badge services. Each step runs in a scope of its own with a fresh `AppDbContext` on the same
    connection, as a request would: the conditional updates bypass the change tracker, so a shared context would read
    stale entities.

## Auction tests (#215)
- `AuctionTestSupport` holds what the auction test classes share: a SQLite context (`CreateSqliteDbContext`), a second
  context on the same connection (`OtherContext`), the seed helpers and a clock that starts at a fixed moment.
  `SeedBottle(…, withPhoto: true)` gives a bottle the photo a lot needs (#237).
- The services use `ExecuteUpdateAsync` throughout, so their tests run on SQLite; time comes from a `TimeProvider`
  (`MutableTimeProvider`, `.claude/rules/backend/time.md`), so a test moves the clock past an end or a deadline.
- One class per service, decorator and helper: `AuctionServiceTests`, `AuctionValidationDecoratorTests`,
  `AuctionDealServiceTests`, `AuctionDealValidationDecoratorTests`, `AuctionCloserTests`, `AuctionCloseJobTests`,
  `AuctionPricingTests`, `AuctionOptionsTests` (the bounds and the configuration binding), `E2eAuctionServiceTests`
  (the E2E suite's end-now, with a mocked and with the real closer).
