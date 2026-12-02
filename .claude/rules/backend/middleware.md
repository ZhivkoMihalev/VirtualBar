---
paths:
  - "VirtualBar.Api/**"
---

# Middleware

Located in `VirtualBar.Api/Middleware/`. Registered in `Program.cs` in this exact order:

```
UseForwardedHeaders                  (only with ForwardedHeaders:Enabled, #186)
→ UseCors
→ RequestResponseLoggingMiddleware   (outermost logger)
  → GlobalExceptionMiddleware        (catches unhandled exceptions)
    → UseStaticFilesOfWebApp         (UseDefaultFiles + UseStaticFiles: the uploads and the React build)
    → UseRateLimiter                 (the auth rate limit, `RateLimiting:AuthPermitLimit`)
    → UseAuthentication
    → UseAuthorization
    → MapControllers
    → MapWebApp                      (index.html for every page route, after the controllers)
```

`UseStaticFilesOfWebApp` and `MapWebApp` (`WebAppExtensions`, #185) serve the React app when the web root holds its
build, as in the Docker image; without one every request is answered as before. Details:
`.claude/rules/deploy/docker-image.md`.

## Forwarded headers
Behind a reverse proxy (Azure App Service, Container Apps) every request comes from the proxy's address, over http.
`ForwardedHeaders:Enabled` (default `false`) adds ASP.NET Core's `UseForwardedHeaders` first in the pipeline (#186):
- it reads `X-Forwarded-For` and `X-Forwarded-Proto`, so the auth rate limit's partition, the request log and the
  scheme are the client's;
- `ForwardLimit = 1`: only the last address, the one the proxy appended, counts; an `X-Forwarded-For` a client sends
  itself cannot choose its rate limit partition;
- any proxy is trusted (`KnownNetworks` and `KnownProxies` cleared), so it is on only where every request comes through
  the proxy. Off, the header is ignored.

`VirtualBar.HttpTests/Proxy/ForwardedHeadersTests.cs` pins it, on the `BehindProxy` hosts of `ApiHosts`
(`.claude/rules/testing/http.md`). Production: `PRODUCTION.md`, section 14.

## RequestResponseLoggingMiddleware

Logs every HTTP request and response using Serilog (`ILogger<RequestResponseLoggingMiddleware>`):
- **`→`** on arrival — method, path, query string, remote IP (the client's, behind a proxy with forwarded headers on)
- **`←`** in `finally` — method, path, status code, elapsed ms, authenticated user ID

Log level varies by status code: `Information` (2xx/3xx), `Warning` (4xx), `Error` (5xx).

## GlobalExceptionMiddleware

Catches all unhandled exceptions that escape the controller/service layer:
- **Client disconnected** (`context.RequestAborted` cancelled) → `LogDebug` with the exception, no response written,
  whichever exception reports it (#150): while a query runs, the SQL client reports the cancellation as a
  `SqlException` or an `InvalidOperationException`, not an `OperationCanceledException`. A real error thrown just as the
  client leaves is logged at `Debug` too, with its exception, so it stays findable.
  - EF Core logs a cancelled command or query at `Debug` itself, but a cancelled connection open as an error. So
    `AppDbContext` lowers EF's `RelationalEventId.ConnectionError` to `Debug` and logs the failure through
    `ConnectionErrorLoggingInterceptor` (#194): at `Debug` when the open's `cancellationToken` was cancelled, as an
    error otherwise, so a real connection failure, at startup or in a background job too, stays an error. See
    `.claude/rules/database/app-db-context.md`.
- Any exception while the client is still connected → `LogError` with full stack trace, returns `500` JSON:
  ```json
  { "status": 500, "title": "An unexpected error occurred.", "traceId": "..." }
  ```
- If response has already started streaming → logs the error but writes nothing (can't change headers)

`VirtualBar.Tests/Api/GlobalExceptionMiddlewareTests.cs` pins it, with the request log after it as in the pipeline.

**Order matters:** `GlobalExceptionMiddleware` is placed *inside* `RequestResponseLoggingMiddleware` so the logger reads the correct status code (500) after the exception middleware sets it.

## Serilog

Configured in `appsettings.json` under the `"Serilog"` key. Two sinks:
- **Console** — development output
- **File** — `logs/virtualbar-YYYYMMDD.log`, daily rotation, 7-day retention

Microsoft and EF Core namespaces are overridden to `Warning` to suppress noise.
`builder.Host.UseSerilog(...)` in `Program.cs` replaces the default .NET logging provider.
