# Production Checklist

Things to do before going to production.

---

## 0. Docker image

The app ships as one Docker image (#185): the API serves the React app's build, so the app, the API and the uploads
share one address. Details: `.claude/rules/deploy/docker-image.md`.

```bash
docker build -t virtualbar .
```

It listens on port **8080** over plain HTTP (TLS ends at the host's proxy) and runs as a non-root user. On startup it
migrates and seeds the database. It holds no secret: give every setting below as an environment variable, with `__` in
place of `:`. An item of a list takes its number too: `Cors__AllowedOrigins__0` is the first one.

| Variable | Section |
|---|---|
| `ConnectionStrings__Default` | 3 |
| `Jwt__Key` | 1 |
| `Email__SmtpHost`, `Email__SmtpPort`, `Email__Username`, `Email__Password`, `Email__FromAddress`, `Email__FrontendBaseUrl` | 2 |
| `AdminEmail` | 4 |
| `Cors__AllowedOrigins__0` | 5 |
| `AllowedHosts` | 7 |
| `Anthropic__ApiKey` | 13 |
| `ForwardedHeaders__Enabled` | 14 |

Every other setting has a default that works; section 15 lists them.

Mount a persistent volume at `/app/wwwroot/uploads` (section 8).

**Try it locally first:** copy `.env.example` to `.env`, fill it in, and run `docker compose up --build`. It starts SQL
Server and the app on http://localhost:8080.

**Before a deploy behind a proxy** (Azure App Service, Container Apps):
- Set `ForwardedHeaders__Enabled=true` (section 14), or the auth rate limit is shared by every user.
- The API runs on **.NET 10** (#174). The image brings its own runtime; a host that runs the published app without the
  image (an App Service code deploy) must be set to the .NET 10 stack.

---

## 1. JWT Secret Key

`Jwt:Key` is not set in `appsettings.json` — add it in production config or as an environment variable. The app refuses
to start without it, or with one shorter than 32 bytes. `Jwt:Issuer` and `Jwt:Audience` already have the values below.

```json
"Jwt": {
  "Key": "<at least 32 random characters>",
  "Issuer": "VirtualBar",
  "Audience": "VirtualBarClient"
}
```

**Generate one**, with a generator meant for secrets (`Get-Random` is not):
```powershell
$bytes = New-Object byte[] 48
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
[Convert]::ToBase64String($bytes)
```
or, where OpenSSL is installed, `openssl rand -base64 48`.

> Never commit the real key. Use an environment variable or secrets manager.

---

## 2. Email (SMTP)

Set these as environment variables, or in `appsettings.Production.json`, which git and the Docker build ignore:

```json
"Email": {
  "SmtpHost": "smtp.gmail.com",
  "SmtpPort": 587,
  "Username": "your-gmail@gmail.com",
  "Password": "<Google App Password>",
  "FromAddress": "your-gmail@gmail.com",
  "FromName": "caskly.bar",
  "FrontendBaseUrl": "https://caskly.bar"
}
```

`FrontendBaseUrl` is the site's public address: the links in the emails open it, and the emails load their logo from
it (`/brand/caskly-email-logo.png`), so the logo shows only once the site answers there.

**Without working email nobody new can log in:** `Identity:RequireConfirmedEmail` is `true`, so a new account must first
open the link in its email. The app connects with STARTTLS, so `SmtpPort` must be a STARTTLS port (587).

**Google App Password:** Google Account → Security → 2-Step Verification → App passwords.

> For higher volume (>500 emails/day) — migrate to Resend, SendGrid, or Mailgun; only `SmtpHost`, `SmtpPort`, `Username`, `Password` change.

---

## 3. Database Connection String

```json
"ConnectionStrings": {
  "Default": "Server=<host>;Database=VirtualBar;User Id=<user>;Password=<pass>;TrustServerCertificate=True"
}
```

> Never commit a connection string with real credentials.

---

## 4. Admin User

```
AdminEmail=admin@your-domain.com
```

Register the user normally — on next startup they automatically receive `IsAdmin = true`, and their email counts as
confirmed.

---

## 5. CORS

The site needs no CORS: it calls the API at its own address (`/api`), in the Docker image and on any host that forwards
`/api` and `/uploads` to the API (section 9). CORS is only for a page on another address that calls the API from the
browser.

`Cors:AllowedOrigins` lists the addresses that may. The default is `http://localhost:5173`, the development server, so
in production put the site's own address in its place:

```
Cors__AllowedOrigins__0=https://your-domain.com
```

Or in `appsettings.Production.json`:
```json
"Cors": {
  "AllowedOrigins": [ "https://your-domain.com" ]
}
```

Write the scheme and the host, with no path and no slash at the end. A second address is `Cors__AllowedOrigins__1`.

---

## 6. HTTPS

Let the host send HTTP requests on to HTTPS, with no change in the code:
- **Azure Container Apps** does so by default.
- **Azure App Service** does so once "HTTPS Only" is on; it is off by default.

Only where the host cannot, add this to `Program.cs`, **after** the block that reads `ForwardedHeaders:Enabled`:

```csharp
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
    app.UseHsts();
}
```

It needs two settings:
- `ForwardedHeaders__Enabled=true` (section 14). Without it, or with the code before that block, every request looks like
  HTTP to the app, and the redirect never ends.
- `ASPNETCORE_HTTPS_PORT=443`. The app itself listens on plain HTTP, so without it there is no redirect, only a warning in
  the log: "Failed to determine the https port for redirect."

---

## 7. AllowedHosts

Currently `"*"` in `appsettings.json`. Change to the specific domain, or to several with `;` between them:

```
AllowedHosts=your-domain.com
```

The app then answers `400` to a request for any other host name, a health check by IP address included.

---

## 8. Uploads Directory

Uploaded images are stored in `wwwroot/uploads/`. In production this directory must be:
- Outside the deploy directory (so it is not wiped on every deploy), **or**
- A mounted volume (e.g. an Azure Files share). The app writes files to a folder: it cannot use Azure Blob or AWS S3
  directly.

> When deploying with Docker: mount `/app/wwwroot/uploads` as a persistent volume. `docker-compose.yml` does so with
> its `uploads` volume.

---

## 9. Frontend Build

The Docker image builds the React app itself and the API serves it (section 0). Without Docker, build it from the repo
root (npm workspaces: one install covers `VirtualBar.Web` and `VirtualBar.Web.Tests`):

```bash
npm ci
npm run build
```

Output is in `VirtualBar.Web/dist/`. Serve via:
- the API itself: copy it into the API's `wwwroot`, as the Docker image does, **or**
- Static hosting (Netlify, Vercel, Azure Static Web Apps), **or**
- Nginx in front of the .NET API

The build calls the API at the address it was opened from. So a static host or Nginx must:
- forward `/api` and `/uploads` to the API;
- answer every other path that is not a file with `index.html`, or a reload of `/product/<id>` gives a 404.

The proxy in `vite.config.ts` works only in the development server (`npm run dev`), never in the build.

---

## 10. Serilog — Log Files

In production, log files land in `logs/` in the folder the app starts from: one file a day, the last 7 are kept. How much
is logged is `Serilog:MinimumLevel:Default` (`Information`). Make sure:
- The directory has write permissions
- Log aggregation or monitoring is in place (e.g. Seq, ELK, Azure Monitor)

In the Docker image that is `/app/logs`, inside the container, so the files go with it. The same lines go to the
console, which `docker logs` and the host's log service collect.

---

## 11. Password Reset Token Lifetime

The confirmation and reset links are signed with the Data Protection keys, which the app keeps in the database
(`DataProtectionKeys` table, #187): a link sent before a restart, a deploy or by another instance still works. Nothing
to set. The keys are stored unencrypted, hence the "No XML encryptor configured" warning at startup; anyone who can
read the database can make a valid reset link, so protect the database accordingly.

ASP.NET Core Identity generates reset tokens valid for **1 day** by default. To change:

```csharp
builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
    options.TokenLifespan = TimeSpan.FromHours(2));
```

---

## 12. ASPNETCORE_ENVIRONMENT

```
ASPNETCORE_ENVIRONMENT=Production
```

The Docker image sets it.

In Production: OpenAPI/Scalar UI are disabled automatically (see `Program.cs`).

---

## 13. Anthropic — Collection Value price research

The Collection Value feature calls the **Anthropic Messages API** (`web_search` tool) to research indicative bottle prices. Before enabling it in production:

- **API key:** set `Anthropic:ApiKey` via environment variable / user-secrets (it is empty in `appsettings.json` — never commit it).
  ```json
  "Anthropic": { "ApiKey": "<your key>", "Model": "claude-sonnet-4-6", "UseProviderStats": true }
  ```
- **Without a key** set `Anthropic__UseProviderStats=false`: it is on by default, and every estimate would call the API
  with no key and be refused. The platform's own sales still give estimates (`InternalProvider`, section 15).
- **Enable web search** for the organisation in the Anthropic Console — otherwise the tool call fails soft (no estimate, logged).
- **Cost guardrails** (all in `appsettings.json`): `Anthropic:DailyCallBudget` caps billed calls per UTC day; `Pricing:SnapshotTtlDays` (5-day cache) + `Pricing:PreWarmTopNBottles` bound total spend. Tune to your budget.
- **Kill switches:** `Anthropic:UseProviderStats` toggles the Claude provider entirely; `Pricing:RefreshEnabled` toggles the pre-warm background job.
- **Legal:** estimates are indicative and always display their citations (Anthropic requirement). Get legal sign-off before a public/commercial launch.

---

## 14. Behind a reverse proxy — `ForwardedHeaders:Enabled`

Azure App Service and Container Apps put a proxy in front of the app: it ends TLS, and every request reaches the app
from the proxy's address, over http. Without this setting the auth rate limit (10 requests a minute per address) is then
one limit for all users together, and the request log records the proxy's address (#186).

```
ForwardedHeaders__Enabled=true
```

The app then reads, first in its pipeline:
- the client's address from `X-Forwarded-For`, only the last one, which the proxy appended. An address a client writes
  into the header itself comes before it and is ignored, so no client can choose its own rate limit;
- the scheme from `X-Forwarded-Proto`, so a request the proxy received over HTTPS is `https` to the app. Needed before
  `UseHttpsRedirection` (section 6), which would otherwise redirect in a loop.

It trusts any proxy, so turn it on **only where every request comes through the proxy**. Where clients can reach the
app directly, each one could pick its own address. It is off by default: `dotnet run`, the tests and
`docker compose up` have no proxy.

---

## 15. Optional settings

All of these have working defaults in the app. Change one only to change what it does.

### Settings that stop the app when they are wrong
A value out of bounds stops the app at startup, with a message that names the setting.

| Setting | Default | Allowed | What it sets |
|---|---|---|---|
| `DealRatings:RatingWindowDays` | 14 | 1–90 | Days to rate a deal after it ends |
| `Auctions:MaxRunningPerSeller` | 10 | 1–100 | Running auctions one seller may have |
| `Auctions:MaxBottlesPerLot` | 50 | 1–200 | Bottles in one lot (*) |
| `Auctions:MaxAmount` | 1000000 | above 0 | The highest price or bid (*) |
| `Auctions:AllowedDurationsDays` | 1, 3, 5, 7, 10, 14 | each 1–30 | Durations a seller may choose (*) |
| `Auctions:DefaultDurationDays` | 7 | one of the allowed | The duration chosen at first (*) |
| `Auctions:ExtendWindowMinutes` | 2 | 1–30 | How far a late bid moves the end |
| `Auctions:EndingSoonMinutes` | 60 | 5–1440 | How long before the end bidders are told |
| `Auctions:DecisionHours` | 48 | 1–168 | The deadline after a buyer backs out |
| `Auctions:DefaultIncrementPercent` | 5 | 1–50 | The bid step when the seller sets none |
| `Auctions:JobIntervalSeconds` | 60 | 10–600 | How often ended auctions are closed |

(*) The site's form holds the same value in `VirtualBar.Web/src/lib/auctions.ts`. Change both and build the site again,
or the form and the API disagree.

`Auctions__AllowedDurationsDays__0` replaces the first duration and `Auctions__AllowedDurationsDays__6` adds a seventh. No
environment variable makes the list shorter: for that, change it in `VirtualBar.Api/appsettings.json`.

### Settings that are not checked at startup

| Setting | Default | What it sets |
|---|---|---|
| `RateLimiting:AuthPermitLimit` | 10 | Requests a minute to `/api/auth` (login, registration…) from one address |
| `Jwt:AccessTokenLifetimeMinutes` | 1440 | How long a login lasts |
| `InternalProvider:UseProviderStats` | true | Price estimates from the platform's own sales |
| `InternalProvider:MinSamples` | 3 | Prices needed for a high confidence |
| `InternalProvider:MinApproxSamples` | 2 | Prices needed for a medium confidence |
| `Pricing:FxToBase` | EUR 1, GBP 1.17, USD 0.92 | Exchange rates to `Pricing:BaseCurrency`, updated by hand |
| `Pricing:RefreshIntervalHours` | 24 | How often the pre-warm job runs |

`RateLimiting:AuthPermitLimit` must be above 0: the app starts with 0, but then every login answers `500` (#292). Leave it
at 10 in production; only the E2E tests raise it.

### Never set these in production
- `Email:PickupDirectory` writes the emails to a folder instead of sending them, and `E2E:Enabled` lets any collector
  end any auction. The app refuses to start with either of them.
- `Identity:RequireConfirmedEmail` stays `true`. With `false` anyone can register with somebody else's email.
