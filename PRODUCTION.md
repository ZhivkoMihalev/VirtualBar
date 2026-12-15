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
place of `:`.

| Variable | Section |
|---|---|
| `ConnectionStrings__Default` | 3 |
| `Jwt__Key` | 1 |
| `Email__SmtpHost`, `Email__SmtpPort`, `Email__Username`, `Email__Password`, `Email__FromAddress`, `Email__FrontendBaseUrl` | 2 |
| `AdminEmail` | 4 |
| `Anthropic__ApiKey` | 13 |
| `ForwardedHeaders__Enabled` | 14 |

Mount a persistent volume at `/app/wwwroot/uploads` (section 8).

**Try it locally first:** copy `.env.example` to `.env`, fill it in, and run `docker compose up --build`. It starts SQL
Server and the app on http://localhost:8080.

**Before a deploy behind a proxy** (Azure App Service, Container Apps):
- Set `ForwardedHeaders__Enabled=true` (section 14), or the auth rate limit is shared by every user.
- The API runs on **.NET 10** (#174). The image brings its own runtime; a host that runs the published app without the
  image (an App Service code deploy) must be set to the .NET 10 stack.

---

## 1. JWT Secret Key

`Jwt:Key` is not set in `appsettings.json` — add it in production config or as an environment variable.

```json
"Jwt": {
  "Key": "<at least 32 random characters>",
  "Issuer": "VirtualBar",
  "Audience": "VirtualBarClient"
}
```

**Generate one:**
```powershell
[Convert]::ToBase64String((1..32 | ForEach-Object { Get-Random -Maximum 256 }) -as [byte[]])
```

> Never commit the real key. Use an environment variable or secrets manager.

---

## 2. Email (SMTP)

Fill in `appsettings.Production.json` (or environment variables):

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

In `appsettings.Production.json`:
```json
"AdminEmail": "admin@your-domain.com"
```

Register the user normally — on next startup they automatically receive `IsAdmin = true`.

---

## 5. CORS

The Docker image serves the React app from the API's own address, so it needs no CORS. Only a frontend hosted
elsewhere does.

In `Program.cs` CORS is hardcoded to `http://localhost:5173`. Change to the real domain:

```csharp
policy.WithOrigins("https://your-domain.com")
```

Or move it to `appsettings.json`:
```json
"AllowedOrigins": [ "https://your-domain.com" ]
```

---

## 6. HTTPS

Behind a proxy that ends TLS, turn on `ForwardedHeaders:Enabled` first (section 14). Then add to `Program.cs` after
`app.Build()`:

```csharp
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
    app.UseHsts();
}
```

---

## 7. AllowedHosts

Currently `"*"` in `appsettings.json`. Change to the specific domain:

```json
"AllowedHosts": "your-domain.com"
```

---

## 8. Uploads Directory

Uploaded images are stored in `wwwroot/uploads/`. In production this directory must be:
- Outside the deploy directory (so it is not wiped on every deploy), **or**
- A mounted volume / blob storage (Azure Blob, AWS S3)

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

Make sure the Vite proxy config (`vite.config.ts`) points to the production API URL.

---

## 10. Serilog — Log Files

In production, log files land in `logs/` next to the binary. Make sure:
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

