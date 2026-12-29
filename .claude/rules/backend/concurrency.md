---
paths:
  - "VirtualBar.Infrastructure/Services/**"
  - "VirtualBar.Infrastructure/Persistence/AppDbContext.cs"
---

# Two requests at the same moment

A check followed by a save lets a second request in between. So the **database** decides who was first, and the check in
the decorator only gives a clear message earlier. What each feature protects stands in its domain rule.

## A status or a quantity: one conditional update
What two requests can change at once changes in one `ExecuteUpdateAsync` whose `Where` holds the condition.

```csharp
var claimed = await db.Offers
    .Where(o => o.Id == offerId && !o.IsDeleted && o.Status == OfferStatus.Pending)
    .ExecuteUpdateAsync(setters => setters
        .SetProperty(o => o.Status, OfferStatus.Declined)
        .SetProperty(o => o.UpdatedAt, now), cancellationToken);

if (claimed == 0)
    return Result<OfferDto>.Conflict("Only pending offers can be declined.");
```

- **Zero changed rows means the race is lost:** `Conflict`, no notification and no badge.
- It sets `UpdatedAt` itself.
- Every `SetProperty` reads the row as it was before the update (`BottleReservations.ReserveAsync` relies on it).
- **It goes past the change tracker:** an entity loaded before it is stale. Read it again with `AsNoTracking`, as
  `OfferService.LoadFreshAsync` does.
- Bottles are reserved and freed only through `BottleReservations`, and moved to a buyer only through `BottleTransfer`
  (`.claude/rules/domain/offers.md`, `.claude/rules/domain/auctions.md`).
- When to ask before using it: `CLAUDE.md` → CRITICAL RULES.

## Steps that belong together: one transaction
- The service opens it (`db.Database.BeginTransactionAsync`); a helper it calls works inside it and never opens its own.
- Leaving early without `CommitAsync` rolls everything back, the claim included.
- **Notifications and badges come after the commit:** a deal that was rolled back must tell nobody.
- **Deadlocks:** requests that lock rows in a different order can block each other on SQL Server, and the loser answers
  `500`.
  - Several rows are locked in one fixed order: a lot's bottles by `BottleId`.
  - A transaction touches only the rows it needs. Declining the other offers on a sold-out bottle runs after the commit
    for this reason (`.claude/rules/domain/offers.md`).

## Only one per user: a unique index
It guards one review of a bottle, one pending offer on it, one like, one rating of a deal, one open deal of an auction,
one pending product request, one live product per key, one badge of a kind and one price snapshot per key.
- Where rows are soft-deleted the index is filtered (`WHERE [IsDeleted] = 0`, plus the status where only an open one
  counts), so a deleted row does not block a new one. A junction has its composite primary key.
- `catch (DbUpdateException)` around that `SaveChangesAsync` handles the lost race. The answer fits the case:
  - usually the same `Conflict` as the decorator's check (`BottleReviewService`, `ProductAdminService`);
  - success where both requests wanted the same (`AuctionService.WatchAsync`);
  - the next one in a loop (`BadgeService`), or the values written onto the winner's row (`PriceEstimationService`).
- **The refused row stays tracked** and would fail the next save too. Where the same context is used again (a loop, a
  service another service calls), detach it (`EntityState.Detached`) or call `ChangeTracker.Clear()`. A method that
  answers `Conflict` and ends the request may leave it.

## Tests
- On SQLite: EF InMemory supports neither `ExecuteUpdateAsync` nor unique indexes (`.claude/rules/testing/backend.md`).
- The lost race is a test of its own, with the notifications checked as not sent.
- What only SQL Server shows, deadlocks and requests at the same moment, is tested over HTTP: `RacingDealTests` and
  `AuctionBidConcurrencyTests` (`.claude/rules/testing/http.md`).
