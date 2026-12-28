---
paths:
  - "VirtualBar.Infrastructure/Services/**"
  - "VirtualBar.Application/DTOs/**"
---

# Mapping entities to DTOs

Mapping is **manual**. No AutoMapper, Mapster or Mapperly without the owner's decision (2026-12-28, #256): written by
hand, a renamed property is a compile error, and a query reads only the columns its DTO needs.

## One place per DTO
A DTO's properties, filled from the same entity, are listed **once**. A second place that needs them calls the first:
a copy that misses a new property gives an answer with an empty field, and no error.

## Which form

| When | Form | Example |
|---|---|---|
| A list or a read-only answer, one query | a projection in the query, `.Select(x => new XxxDto { … })` | `ProductCatalogService` |
| The same projection in several queries | a `static readonly Expression<Func<TEntity, TDto>>`, given to `.Select(…)` | `WishListService.ToDto`, `UserFollowService.ToSummary` |
| An entity already loaded | a private static method of the service (not static when it needs a setting) | `BottleService.MapToDto`, `OfferService.Map` |
| A second service needs the same DTO | an `internal static class XxxMapping` in `Services/`, holding one of the two forms above | `ProductMapping`, `ReviewMapping`, `BottleImageMapping` |

- An overload with other parameters calls the full one, as `OfferService.Map(offer)` does.
- After an insert, an answer that needs names from other tables reads the row back through the list's own projection
  (`WishListService.AddItemAsync`), rather than building the DTO a second time.
- EF cannot translate a method of ours to SQL. In the last `Select` of a query it runs in memory, on the whole entity;
  anywhere else the query fails. So a rule such as the brand's fallback to the distillery exists twice: written out in
  the queries, and as `ProductMapping.BrandOf` for a loaded product. Change them together
  (`.claude/rules/domain/bottle-names.md` lists them).

## Not a copy
- One DTO filled from different sources: a `FeedItemDto` for each kind of item, a `PriceEstimateDto` from a provider's
  answer and from a stored snapshot.
- Two DTOs with fields in common, such as `WishListItemDto` and `PublicWishListItemDto`: they may grow apart.

## A new property
- Fill it in every place that builds the DTO: search for `new XxxDto` and for the mapping's own name.
- A test checks it on every way the DTO leaves the API. `Assert.Equivalent(expected, dto, strict: true)` with an
  anonymous object that lists every property fails on one that nobody expected, so the test cannot forget it. Give the
  property a value other than its default: a forgotten `0`, `false` or `null` looks right.
