---
paths:
  - "**/appsettings*.json"
  - "VirtualBar.Application/Options/**"
  - "VirtualBar.Api/Program.cs"
  - "VirtualBar.Infrastructure/DependencyInjection.cs"
  - "**/StartupGuardTests*"
  - "PRODUCTION.md"
  - "docker-compose.yml"
  - ".env.example"
---

# Settings

## Where a setting lives
- **In an options class** in `VirtualBar.Application/Options/`, with a `SectionName`, bound in `DependencyInjection.cs`
  and read through `IOptions`. A single value that only `Program.cs` needs is read there (`RateLimiting:AuthPermitLimit`).
- **With a working default** in the options class, repeated in `appsettings.json`, so the app starts without it. The older
  `PricingOptions`, `AnthropicOptions` and `InternalProviderOptions` have theirs only in `appsettings.json`.
  - Only `Jwt:Key` and `ConnectionStrings:Default` have none.
  - An array property starts null, with its default in a separate property (`AuctionOptions.Durations`): the binder
    appends the configured values to an initial array.
- **A secret never goes into `appsettings.json`.** `Email:Password` and `Anthropic:ApiKey` are empty there. Development
  keeps them in `appsettings.Development.json`, production in environment variables (`Jwt__Key`); git ignores
  `appsettings.Development.json`, `appsettings.Production.json` and `.env`.

## Checked at startup
A value that does harm when mistyped stops the app at startup, before `Build()`, with a message that names the setting.
Without the check it would show later, in a request: a login limit of 0 answered `500` to every login (#292).
- `Jwt:Key`: at least 32 bytes and not the placeholder.
- `DealRatings:RatingWindowDays` and every `Auctions` setting: their bounds, in the options class
  (`DealRatingOptions.MinRatingWindowDays`, `AuctionOptions.Validate`).
- `RateLimiting:AuthPermitLimit`: above 0.
- **For development only:** `Email:PickupDirectory` and `E2E:Enabled` stop the app in any other environment. A new one of
  this kind does the same.

`StartupGuardTests` has a test for each, below and above the bounds and with text in place of a number
(`.claude/rules/testing/http.md`).

## In the same PR
- **`PRODUCTION.md`:** a line for every setting production may change: section 15 for an optional one, with its default
  and its bounds. `check.mjs` finds a name there that the app does not have and a section of `appsettings.json` that
  `PRODUCTION.md` leaves out, but not a wrong default.
- **`docker-compose.yml` and `.env.example`:** only when the local stack needs it
  (`.claude/rules/deploy/docker-image.md`).
- **The feature's rule** describes what the setting does (`.claude/rules/domain/auctions.md` → Settings).
- A limit the page checks too stands in both places; `PRODUCTION.md` marks it with (*) (`src/lib/auctions.ts`).
- The E2E workflow and the `api-e2e` configurations, when the suite needs another value (`.claude/rules/ci/e2e.md`).
