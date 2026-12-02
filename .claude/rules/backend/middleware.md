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
- `OperationCanceledException` when client disconnected → `LogDebug`, no response written
- Any other `Exception` → `LogError` with full stack trace, returns `500` JSON:
  ```json
  { "status": 500, "title": "An unexpected error occurred.", "traceId": "..." }
  ```
- If response has already started streaming → does nothing (can't change headers)

**Order matters:** `GlobalExceptionMiddleware` is placed *inside* `RequestResponseLoggingMiddleware` so the logger reads the correct status code (500) after the exception middleware sets it.

## Serilog

Configured in `appsettings.json` under the `"Serilog"` key. Two sinks:
- **Console** — development output
- **File** — `logs/virtualbar-YYYYMMDD.log`, daily rotation, 7-day retention

Microsoft and EF Core namespaces are overridden to `Warning` to suppress noise.
`builder.Host.UseSerilog(...)` in `Program.cs` replaces the default .NET logging provider.
