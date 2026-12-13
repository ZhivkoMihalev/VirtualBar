# Result\<T\>

All service methods return `Result<T>` (never throw for expected failures):

```csharp
public async Task<Result<BottleDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken)
{
    var bottle = await db.Bottles.FindAsync(id, cancellationToken);
    if (bottle is null) return Result<BottleDto>.Fail("Bottle not found.");
    return Result<BottleDto>.Ok(Map(bottle));
}
```

Controllers translate results to HTTP via the `ToActionResult` extension (`VirtualBar.Api/Extensions/ResultExtensions.cs`):

```csharp
return result.Success ? Ok(result.Data) : result.ToActionResult(this);
```

Decorators use typed factory methods — never `Fail()` for infrastructure errors:
```csharp
Result<T>.NotFound("Bottle not found.")   // → 404
Result<T>.Forbidden("Forbidden.")         // → 403
Result<T>.Conflict("Already exists.")     // → 409
Result<T>.Fail("Name is required.")       // → 400 (validation)
```

## Error body and reasons
- The error body is `{ error }`.
- `Fail` and `Conflict` take an optional **reason**: a stable, machine-readable value that `ToActionResult` adds as
  `{ error, reason }`, so the frontend can show a translated message instead of the English `error` text.
- The auth endpoints use it: `AuthErrorReasons` in `VirtualBar.Application/Common` (`InvalidCredentials`, `LockedOut`,
  `EmailNotConfirmed`, `EmailTaken`). The frontend translates them in the `authErrors` i18n namespace via
  `src/lib/authErrors.ts`.
- The offer endpoints send `OfferErrorReasons.NoBottleLeft` with the `409` for a bottle whose every bottle is reserved
  for buyers (#130); the offers page shows `offers.errorNoBottleLeft` for it.
- The product edit endpoint sends `ProductErrorReasons.DuplicateProduct` with the `409` for fields another live product
  already has (#126); the edit dialog then offers the merge.
- A sale needs a photo of the bottle (#237): listing it, starting an auction with it and removing its last photo
  while it is on sale send `BottleErrorReasons.PhotoRequired` with the `409` (`AuctionErrorReasons.PhotoRequired` is
  the same value); the panel and the start dialog show `bottle.photoRequiredToSell`, `bottle.keepLastPhoto` and
  `auctions.errorPhotoRequired` for it.
- The auction endpoints send `AuctionErrorReasons` (#215, `.claude/rules/domain/auctions.md`); a refused bid's `409`
  also carries the auction as it now stands: `{ error, reason, auction }`.
- Reason values are API contract: never rename one.
- Login deliberately has a single `InvalidCredentials` for unknown email and wrong password, so it does not reveal
  which accounts exist. That includes an unconfirmed account: `EmailNotConfirmed` comes only after the right password
  (#95; details in `.claude/rules/domain/users.md`).
