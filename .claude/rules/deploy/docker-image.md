---
paths:
  - "Dockerfile"
  - ".dockerignore"
  - "docker-compose.yml"
  - ".env.example"
  - "PRODUCTION.md"
  - "**/WebAppExtensions*"
  - "**/WebAppBuild*"
  - "**/check-docker-image*"
---

# Docker image

VirtualBar ships as **one image** (#185). The API serves the React app's build from its web root, so the app, the API
and the uploads share one address and need no CORS. The owner chose one image over an API image behind nginx
(2026-12-02).

## The image (`Dockerfile`)
Three stages:
1. `node:22-alpine` builds the React app, with Node 22 as in the CI's Frontend job.
   - It installs only the `VirtualBar.Web` workspace (`npm ci --workspace VirtualBar.Web`), then runs `npm run build`.
2. `mcr.microsoft.com/dotnet/sdk:9.0` restores and publishes `VirtualBar.Api` in Release. The project files are copied
   first, so the restore is cached until a package changes.
3. `mcr.microsoft.com/dotnet/aspnet:9.0` runs `VirtualBar.Api.dll`:
   - with the React build (`VirtualBar.Web/dist`) as its `wwwroot`;
   - as the image's non-root user (`APP_UID`), who owns `wwwroot/uploads` and `logs`, where the app writes;
   - on port 8080, plain HTTP (TLS ends at the host's proxy);
   - with `ASPNETCORE_ENVIRONMENT=Production`.
- #174 (.NET 10) moves both .NET tags to `10.0`.
- `.dockerignore` keeps these out of the build:
  - every `appsettings.Development.json` and `.env`;
  - build output (`bin`, `obj`, `node_modules`, `dist`), logs and uploads;
  - the test projects, all but `VirtualBar.Web.Tests/package.json`, which the root lockfile names;
  - `.git`, `.github`, `.claude` and `docs`.

## Settings
The image holds no secret. Every setting comes from an environment variable, with `__` in place of `:`:
`ConnectionStrings__Default`, `Jwt__Key`, `Email__Password`, `AdminEmail`, `Anthropic__ApiKey`. The full list and
what each needs are in `PRODUCTION.md`.

## The React app served by the API
`WebAppExtensions` in `VirtualBar.Api/Extensions` does it; the order is in `.claude/rules/backend/middleware.md`.
- `UseStaticFilesOfWebApp` is `UseDefaultFiles`, so `/` gets `index.html`, then `UseStaticFiles` with the caching:
  - Vite names each file under `/assets` after a hash of its content, so it is cached for a year
    (`public, max-age=31536000, immutable`);
  - `index.html` is never cached (`no-cache`), so a deploy reaches every browser;
  - the uploads and the files of `VirtualBar.Web/public` keep the default.
- `MapWebApp` is a fallback after the controllers. It answers every page route with `index.html`, never cached, so a
  deep link or a reload of `/product/:id` loads the app, and its router shows the page.
  - A page route is a path outside `/api` that is not a file: `{*path:regex(^(?!api(/|$))):nonfile}`.
  - An unknown `/api` route keeps its 404, and a wrong method its 405.
  - A missing file under `/uploads` or `/assets` stays a 404.
- Without a build in the web root, `index.html` is missing, so a page route answers 404 as before. That is the case
  for `dotnet run`, the HTTP tests' other hosts, and the E2E suite on the Vite dev server.
- `WebAppTests` pins all of it on a host whose web root holds a stand-in build (`.claude/rules/testing/http.md`).

## Locally: `docker-compose.yml`
- `db`: SQL Server 2022 with its data in the `db-data` volume. It is healthy once `sqlcmd` answers.
- `app`: the image, built from `Dockerfile` and tagged `virtualbar`. It starts once `db` is healthy, on
  `http://localhost:8080`, and its startup migrates and seeds the `VirtualBar` database.
  - The uploads live in the `uploads` volume at `/app/wwwroot/uploads`, so they survive a new container.
  - Its settings come from `.env` (gitignored), copied from `.env.example`. `DB_PASSWORD` and `JWT_KEY` are required.
  - Email confirmation is off unless `.env` sets SMTP and `REQUIRE_CONFIRMED_EMAIL=true`.
  - The price research (Claude) is off unless `.env` sets `ANTHROPIC_API_KEY` and `PRICE_RESEARCH=true`.
- `docker compose down --volumes` deletes the database and the uploads.

## In CI
The **Docker image** job of `ci.yml` builds the image on every PR and checks it with
`.github/scripts/check-docker-image.sh` (`.claude/rules/ci/workflows.md`). The script also works against
`docker compose up`.

## Known gaps
- Known gap: #186. Behind a proxy the app sees the proxy's address, so the auth rate limit is shared by every user.
- Known gap: #187. The Data Protection keys live inside the container, so confirmation and reset links stop working
  after a restart. The app logs a warning about it at startup.
- Nothing pushes the image to a registry or deploys it yet.

## Related rules
- The middleware order: `.claude/rules/backend/middleware.md`.
- The CI job: `.claude/rules/ci/workflows.md`.
- The `WithWebApp` host: `.claude/rules/testing/http.md`.
