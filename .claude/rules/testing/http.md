---
paths:
  - "VirtualBar.HttpTests/**"
  - "VirtualBar.Api/**"
---

# HTTP tests (`VirtualBar.HttpTests`)

A project of its own, because it is the only backend test layer that needs SQL Server: `VirtualBar.Tests` stays
self-contained and fast. These tests start the real `Program.cs` in memory (`WebApplicationFactory<Program>`; hence
`public partial class Program { }` at the end of `Program.cs`) and send it real HTTP requests, so they cover what the
service tests cannot: DI wiring, middleware, `[Authorize]`/`[AllowAnonymous]`, model validation, JSON shape, status
codes, JWT validation and the startup guards. They are not a place for branch coverage: that stays in `VirtualBar.Tests`.
- **SQL Server, not InMemory/SQLite:** startup applies the SQL Server migrations, and the app relies on filtered unique
  indexes and the case-insensitive collation.
- **One throwaway database per run** (`VirtualBar_HttpTests_<guid>`, `Support/ApiHosts.cs`): the first host's startup
  migrates and seeds it exactly as production does (about 16 s), and it is dropped at the end. It is never the
  development database: only the server is taken from the connection string. Tests keep apart by registering
  collectors with unique emails (`AuthApi.NewEmail`), as the E2E specs do.
- **Every class joins `[Collection(ApiCollection.Name)]`** and the assembly runs one test at a time: the classes share
  `ApiHosts`, and hosts built in parallel can catch each other's startup.
- **Hosts per configuration**, each started once on first use: `ConfirmationOn` (production behaviour),
  `ConfirmationOff` (Development / E2E behaviour), `EmailUnreachable` (confirmation on, SMTP refuses every connection),
  `WithWebApp` (as the Docker image: a stand-in React build, `WebAppBuild`, in its web root, #185), `BehindProxy` and
  `BehindProxyWithoutForwardedHeaders` (every request from the proxy's address, `ProxyConnection`, a startup filter
  passed through `ApiFactory`'s `configureServices`; an auth rate limit of `AuthPermitLimitBehindProxy` = 3; with and
  without `ForwardedHeaders:Enabled`, #186), `Container` and `OtherContainer` (confirmation on, each with a user
  profile of its own that starts empty, `FreshUserProfile`, as two containers on one database have, #187), `E2eEnabled`
  (confirmation off and `E2E:Enabled`, as the E2E workflow runs the app, #215). A new configuration is a new lazy host
  in `ApiHosts`, not a new database.
- **Settings go in through `UseSetting`** (`Support/ApiFactory.cs`), never `ConfigureAppConfiguration`: Program.cs reads
  `Jwt:Key`, `Email:PickupDirectory` and `Identity:RequireConfirmedEmail` before `Build()`, and only `UseSetting` reaches
  it that early. The defaults match the E2E workflow: emails to a temporary pickup folder (`Mailbox` reads them back
  with MimeKit), no Claude calls, no price pre-warm, auth rate limit raised, a random `Jwt:Key`.
- **A temporary web root:** `ApiFactory` also sets `webroot` to a folder of its own (`ApiFactory.WebRoot`), created
  with the factory (a test may list it before the host is up, #68, and static files are served only from a web root that
  exists at startup) and deleted with it. Every upload lands there, never in `VirtualBar.Api/wwwroot`; a test finds an
  uploaded file under it.
- **A class passes on its own too:** no test relies on another class having started a host or set up data (#68).
- **Collectors through the API:** `Collector.RegisterAsync(api, purpose)` registers a collector on `ConfirmationOff`
  and returns their id, email and an `HttpClient` that sends their token. `CollectorApi` sets data up the way the
  frontend does (`AddBottleAsync`, `MakeOfferAsync`, `RequestProductAsync`, …): each call asserts it succeeded and
  returns the new id, so a test states only what it is about.
  - A sale needs a photo (#237), so `CollectorApi.ListForSaleAsync` and `AuctionApi.StartAuctionAsync` upload one first
    (`UploadPhotoAsync`); a test that lists or starts through its own request uploads it itself.
- **Admins:** `Collector.RegisterAdminAsync` sets `IsAdmin` through the app's own `AppDbContext` (`factory.Services`)
  and logs in again, because the `isAdmin` claim is written into the token at login. `AdminEmail` cannot be used: it is
  read only at startup, before the test user exists.
- **`[SqlServerFact]`** (or **`[SqlServerTheory]`** for a data-driven test) for anything that touches the database;
  plain `[Fact]` only for tests that never get past the startup guards. Both skip for the same reason
  (`TestSqlServer.SkipReason`), never in CI.
- **Assert the wire format:** read bodies as `JsonElement` (`AuthApi.JsonAsync`), whose `GetProperty` is
  case-sensitive, so a test also pins the camelCase names and the `{ error, reason }` shape the frontend reads.
- **The access matrix** (`Access/EndpointAccessTests.cs`) reads every controller endpoint from the running app's
  `EndpointDataSource`. The endpoints a visitor may call without a token are written out in its `AnonymousEndpoints`
  list, and the test fails until the attributes and the list agree. So a new `[AllowAnonymous]` endpoint, or a removed
  one, goes into that list in the same change, as a deliberate decision. Every other endpoint must answer 401 without a
  token, and every listed one must answer without 401 or a 5xx. Requests carry placeholder route values and a body in
  the content type the endpoint accepts: routing checks that before authentication, so an upload endpoint answers a
  JSON body with 415, not 401. The OpenAPI and Scalar endpoints (Development only) are not part of the matrix.
- **Other collectors' resources** (`Access/OwnershipTests.cs`): one test per action that changes a user-owned resource,
  called by another collector. Each pins the refusal the API gives today (403; `ReorderBottles` 404, since it only sees
  the caller's own bottles) with `CollectorApi.AssertRefusedAsync`, which also checks the `{ error }` body, so a bare
  framework 404/403 cannot pass for it. A new mutating action on a user-owned resource gets a test here. A success or a
  500 is a bug: file it (`bug-issues.md`), never adjust the test to it.
- **Admin-only actions** (`Access/AdminTests.cs`): each one twice, 403 for a collector and success for an admin.
- **Uploads** (`Uploads/UploadTests.cs`): one theory per case over the six upload endpoints. A PNG sent under an
  `.html` file name is saved as `.png` in the temporary web root and served under `/uploads`, since the extension comes
  from the checked content type, never the file name. An SVG, or a file one byte over the endpoint's limit
  (`.claude/rules/backend/uploads.md`), answers 400 and leaves no file behind. A new upload endpoint joins the `Endpoint`
  enum.
- **Flows** (`Flows/`): a chain across users and services end to end over HTTP, one token per collector, like
  `VirtualBar.Tests/Integration` at service level. `MarketplaceFlowTests` lists a bottle, makes an offer, accepts it
  (the bottle is reserved and off sale) and has the buyer confirm receipt: the bottle leaves the seller's bar, the buyer
  is asked (`AddToBarOffered`) and adds it to their bar, and both collectors get their notifications and their
  `FirstSale` / `FirstPurchase` badges. It also says no and then adds a bottle once (#218), adds a bottle the buyer
  already has to their entry, which then holds 2 and no "bought from" (#220), cancels a deal, and checks that a
  sold-out bottle declines the other offers and refuses new ones (#130).
  - `DealRatingFlowTests` (#128): both sides rate a completed deal, each rating hidden (from the summary and the
    marketplace card too) until the other has rated, then final; a rating shows once the window has closed (the test
    moves the deal back in the app's own database); a cancelled deal can be rated, one awaiting receipt cannot.
  - `AuctionFlowTests` (#215): two bids, the close (`AuctionApi.EndAsync` moves the end into the past in the app's own
    database and runs `IAuctionCloser` as the job would), confirm receipt and add to bar with every notification and
    the `FirstSale`/`FirstAuctionSold`/`FirstPurchase` badges; both sides rating the deal; the winner backing out and
    the seller offering the lot to the next bidder, who accepts.
  - `AuctionBidConcurrencyTests` (#215): 20 bids 5 apart from five collectors at once, with an increment of 10 and the
    automatic one, three rounds each. Every answer is `200`, `400` or `409` with `BidTooLow`; the accepted bids each
    clear the one before, every refused bid was too low for a price the auction had, and the auction holds exactly the
    accepted bids with the highest one leading.
  - `RacingDealTests` (#130): requests sent at the same moment, which only SQL Server can deadlock. Accepts racing for
    the last bottle give one winner per bottle and one `409`; an accept does not wait for another seller's locked offer
    (the test holds the lock in a transaction of its own); offers made during an accept are made or refused, and none of them is left pending on the sold-out bottle (#151).
- Method naming as in the service tests: `<Endpoint>_When<Condition>_<ExpectedOutcome>`.

## Folders
- `Support/`: test host, shared throwaway database, email pickup reader, `[SqlServerFact]`/`[SqlServerTheory]`,
  collectors + admins, setup calls, catalog products with an image and distilleries of their own (`CatalogData`,
  written to the database since no endpoint creates a product outside the admin request flow, nor any distillery),
  auctions (`AuctionApi`: start, bid, end now, a sold auction with its deal)
- `Access/`: access matrix (anonymous list, 401 without a token), other collectors' resources, admin-only actions
- `Auth/`: email confirmation, email failure, error reasons, JWT + logout, password reset (#81); a confirmation and a
  reset link made by one container work on another (`EmailLinkAcrossRestartTests`, #187)
- `Bottles/`: bottle routes: an image is deleted only through its own bottle's route (#72); linking takes a catalog
  product and gives the bottle its image, while an address sent as `{ url }` answers 400 and stores nothing (#131); a
  visitor gets a public bar's bottles without `askingPrice`/`currency`, a collector with them (#103)
  - `SalePhotoTests` (#237): listing a bottle without a photo answers `409` `{ error, reason: "PhotoRequired" }`, and so
    does removing the last photo of a bottle for sale, which stays; removing the cover of one with two photos makes the
    other the cover (#236).
  - `BottleImageCleanupTests` runs the SQL of the #131 data fix (`HideBottleImagesWithArbitraryUrls.CleanupSql`)
    against image rows it writes to the database, and reads the bottles back over HTTP.
- `Feed/`: the home feed on SQL Server: a followed collector's review (its query and JSON shape), the largest `skip`
- `Products/`: the product page: a visitor gets `listingsCount` and `listings: []`, a collector the listings (#102); the
  barcode database (#49): a bottle saved linked with a barcode makes another collector's lookup find the product
  (`source`, `collectors`, the product in the catalog search's shape, #120), an unlinked bottle's barcode answers a
  suggestion, and a barcode that is not 8–14 digits answers 400 on add and on lookup. The admin barcode list and
  removal are in `Access/AdminTests.cs`.
  - `DistilleryPageTests` (#129): the distillery page gives a visitor and a collector the same JSON, counting a bottle
    linked to its product and one typed by hand; the browse with `distilleryId` lists only its products in every order;
    an unknown distillery answers 404 on both.
  - It also covers the profile (#142): an English page with only a Bulgarian description shows it, with the year, the
    website and the photos, the header first. A news post tagged with two distilleries lists on each one's page and in
    the feed, naming both; an unknown distillery answers 404 on the news filter and 400 on a new post.
  - The profile and photo endpoints, each twice, are in `Access/AdminTests.cs`.
  - `ProductEditTests` (#126): an edit that gives a product another live product's fields answers 409 with
    `{ error, reason: "DuplicateProduct" }`, and a merge request without `dryRun` only counts and moves nothing. Each
    admin endpoint (edit form, edit, image, image removal, merge), twice, is in `Access/AdminTests.cs`; the merge there
    moves a collector's bottle and its barcode to the product that stays.
- `Uploads/`: the six multipart upload endpoints: saved + served, wrong type and oversized refused; the temporary web
  root exists before its host (`WebRootTests`, #68)
- `WishList/`: a wish with an outside image is refused with `400`, one with an uploaded image is shown to every collector
  (`WishImageTests`, #297); `WishImageCleanupTests` runs the SQL of that data fix (`ClearOutsideWishImages.CleanupSql`).
- `Flows/`: cross-user flows end to end (offer → accept → confirm receipt or cancel → notifications + badges; deal
  ratings; deals racing each other; an auction from the first bid to the rating, and parallel bids)
- `Auctions/`: the auction endpoints (#215, `AuctionApiTests`): a start answers `201` with its page (each item's
  `imageUrls` and `coverImageUrl`, and the auction's `coverImageUrl`, #237), `400` without the legal notice and `409`
  `PhotoRequired` with a bottle without a photo; a bid answers the new price, `400` `BidTooLow` below the starting
  price, `409` `{ error, reason: "BidTooLow", auction }` from a page another bid made stale (#234), `403` for the
  seller, and `409` `{ error, reason: "AuctionEnded", auction }` once ended; a visitor sees no reserve and no bidder
  names; the list by category; `auctionId` on the public bar and `auctions` on the product page for a visitor;
  watching is idempotent.
  The seller's and the buyer's steps by anyone else are in `Access/OwnershipTests.cs`, the admin cancel in
  `Access/AdminTests.cs`, the settings in `Startup/StartupGuardTests.cs`.
  - `E2eEndpointTests`: on the `E2eEnabled` host the E2E suite's `POST /api/e2e/auctions/{id}/end` sells the lot to the
    leader (`204`), answers `404` `{ error }` once the auction has ended and `401` without a token; without the setting
    the route does not exist (`404`) and the auction runs on.
- `Proxy/`: behind a reverse proxy (#186): two clients through one proxy get an auth rate limit each, an
  `X-Forwarded-For` a client writes itself does not change its partition, and with the setting off the header is
  ignored
- `Startup/`: configuration Program.cs refuses to start with (every `Auctions` setting out of bounds too, and
  `E2E:Enabled` outside Development, #215); how the app's `AppDbContext` logs a database that does not exist yet
  (`NewDatabaseLoggingTests`, #194): no error for the check startup makes, one for a query
- `WebApp/`: the React app served by the API (#185, `.claude/rules/deploy/docker-image.md`). Every page route, `/` and a
  deep link alike, gets `index.html` uncached, and a built file under `/assets` is cached for a year. A `POST` to a page
  is a 405. An unknown `/api` route answers 404 whatever the method, with or without a build, and a known one with the
  wrong method 405, a `GET` too (#229). A missing upload or asset is a 404. Without a build a page route is a 404, as
  before.
