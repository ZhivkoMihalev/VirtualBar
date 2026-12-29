---
paths:
  - "VirtualBar.Domain/**"
  - "VirtualBar.Infrastructure/**"
  - "VirtualBar.Tests/**"
---

# Database — AppDbContext

`AppDbContext` extends `IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>`.

## Global rules
- **Delete behaviour:** all FK delete behavior defaults to `DeleteBehavior.Restrict` (set via a loop in
  `OnModelCreating`). Cascade deletes are added only explicitly per entity.
- **Every `DateTime` round-trips as UTC.**
  - `ConfigureConventions` maps every `DateTime` / `DateTime?` property through `UtcDateTimeConverter` /
    `NullableUtcDateTimeConverter` (`VirtualBar.Infrastructure/Persistence/Conversions/`).
  - Reason: `datetime2` carries no offset, so EF materialises values as `DateTimeKind.Unspecified`, System.Text.Json
    then omits the `Z`, and clients parse UTC as local time. Every timestamp in the API was shifted by the viewer's
    offset (a seconds-old notification rendered as "3h ago" in UTC+3).
  - Reading always re-stamps `Utc`. Writing converts only an explicitly `Local` value and leaves `Unspecified`
    untouched (assumed already UTC — shifting it would corrupt data).
  - Keep writing UTC (`DateTime.UtcNow` or a `TimeProvider`, `.claude/rules/backend/time.md`); **never** compensate for
    the offset on the frontend.
  - Pure conversion — no schema change, no migration.
  - Pinned by `VirtualBar.Tests/Persistence/UtcDateTimeConverterTests.cs`, whose round-trip tests need **SQLite** (EF
    InMemory returns the same CLR instance and so preserves `Kind` on its own, hiding the bug).

## Logging a failed connection
- EF Core 10 logs a connection open that the request's cancellation interrupted at `Debug` ("A connection open was
  canceled"), an error it expects (startup checking whether a new database exists) at `Debug` too, and only a real
  failure as an error (#194). `Program.cs` therefore configures nothing for it.
- EF Core 9 logged a cancelled open as an error, so every request a client aborted while its connection opened left
  one in the log. #194 lowered it with an interceptor; the upgrade to EF Core 10 (#174) made it unnecessary, and it
  went.
- EF Core's error line carries no exception; the exception is logged where it surfaces (`GlobalExceptionMiddleware` in
  a request, see `.claude/rules/backend/middleware.md`).
- Pinned by `VirtualBar.Tests/Persistence/ConnectionErrorLoggingTests.cs` (SQLite on a file that cannot be opened: a
  cancelled open, a failed one) and `VirtualBar.HttpTests/Startup/NewDatabaseLoggingTests.cs` (SQL Server: a database
  that does not exist yet logs no error, a query on it one).

## Key DbSets

| DbSet | Purpose |
|---|---|
| `Bottles` | A collector's bottle — the core entity |
| `BottleImages` | Images attached to a bottle (primary + gallery) |
| `BottleLikes` | Junction: user liked a bottle (composite PK) |
| `BottleComments` | Comments on a bottle |
| `UserFollows` | Junction: follower → followed (composite PK) |
| `Messages` | Direct messages between users |
| `NewsPosts` | Admin-authored news articles (multilingual via `NewsPostTranslations`) |
| `NewsPostTranslations` | Per-language title + content for a `NewsPost` |
| `NewsPostDistilleries` | Junction: news post → a distillery it is about (composite PK; #142) |
| `Notifications` | In-app notifications for users |
| `Distilleries` | Master list of distilleries (seeded on startup via `DistillerySeeder`) |
| `DistilleryCategories` | Junction: distillery → spirit category (composite PK; one distillery can have multiple categories) |
| `DistilleryTranslations` | Per-language description and history of a distillery, admin-written (composite PK; #142) |
| `DistilleryPhotos` | Photos of a distillery an admin uploaded; the primary one is its page's header (#142) |
| `WishListItems` | A collector's desired bottle criteria — matched against listings |
| `Offers` | Purchase offers from one user to another on a specific bottle |
| `DealRatings` | One side's rating of the other after a deal ended (an offer or an auction deal), hidden until both have rated or its window closes (#128, #215) |
| `Auctions` | A collector's auction of a lot of their bottles: prices, end, status (#215) |
| `AuctionItems` | Junction: auction → a bottle entry of its lot, with a quantity (composite PK; #215) |
| `AuctionBids` | Every accepted bid of an auction; never edited or deleted (#215) |
| `AuctionWatches` | Junction: collector → an auction they watch (composite PK; #215) |
| `AuctionDeals` | The sale of a lot to its winner, or its offer to a next bidder (#215) |
| `PriceSnapshots` | Read-through cache of indicative per-product price estimates (5-day TTL) — powers Collection Value |
| `BottleReviews` | One structured review per user per bottle: score 0–100 + tasting notes + flavors |
| `BottleReviewFlavors` | Junction: review → flavor tag (composite PK; up to 5 per review) |
| `UserBadges` | Junction: user → earned achievement badge (composite PK; awards are permanent) |
| `Products` | Canonical spirits catalog (seeded via `ProductSeeder` + admin-approved requests) — powers add-form autocomplete, auto-linking, the barcode lookup |
| `ProductRequests` | User-filed requests to add a missing catalog product — admin approves/rejects; one pending per canonical key |
| `ProductBarcodes` | Barcodes collectors gave a catalog product by saving a linked bottle with one (#49) — the barcode lookup's second source; a removed row is an admin's rejection |
| `ProductRetiredKeys` | Canonical keys an admin edit took off a product (#126); the seeder treats them as present |
| `DataProtectionKeys` | The Data Protection keys that sign the confirmation and reset links (`IDataProtectionKeyContext`, #187), so the links survive a restart — see `.claude/rules/domain/users.md` |

## BaseEntity and soft delete
- All entities extend `BaseEntity` which adds `Id (Guid)`, `CreatedAt`, `UpdatedAt`, `IsDeleted`, `DeletedAt`.
- `BottleLike`, `UserFollow`, `DistilleryCategory`, `BottleReviewFlavor`, `UserBadge`, `NewsPostDistillery`,
  `AuctionItem` and `AuctionWatch` are junction tables with composite PKs — no `BaseEntity`. So are the translation tables `NewsPostTranslation` and
  `DistilleryTranslation`.
- **Soft delete:** an entity that extends `BaseEntity` is deleted by setting `IsDeleted = true` and `DeletedAt`, and
  every query filters `!IsDeleted`.
- Only rows without `BaseEntity` are removed physically: unlike, unfollow and unwatching an auction (#215) delete their
  row, a review update replaces its flavor rows, a news update replaces its distillery tags, and a distillery profile
  update removes a language it leaves out (#142).
