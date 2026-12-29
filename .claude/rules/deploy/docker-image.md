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
2. `mcr.microsoft.com/dotnet/sdk:10.0` restores and publishes `VirtualBar.Api` in Release. The project files are copied
   first, so the restore is cached until a package changes.
3. `mcr.microsoft.com/dotnet/aspnet:10.0` runs `VirtualBar.Api.dll`:
   - with the React build (`VirtualBar.Web/dist`) as its `wwwroot`;
   - as the image's non-root user (`APP_UID`), who owns `wwwroot/uploads` and `logs`, where the app writes;
   - on port 8080, plain HTTP (TLS ends at the host's proxy, so a deploy behind one sets `ForwardedHeaders:Enabled`,
     see `.claude/rules/backend/middleware.md`);
   - with `ASPNETCORE_ENVIRONMENT=Production`.
- Both .NET tags follow the projects' target framework, .NET 10 since #174.
- `.dockerignore` keeps these out of the build:
  - every `appsettings.Development.json`, `appsettings.Production.json` and `.env`;
  - build output (`bin`, `obj`, `node_modules`, `dist`), logs and uploads;
  - the test projects, all but `VirtualBar.Web.Tests/package.json`, which the root lockfile names;
  - `.git`, `.github`, `.claude` and `docs`.

## Settings
The image holds no secret. Every setting comes from an environment variable, with `__` in place of `:`:
`ConnectionStrings__Default`, `Jwt__Key`, `Email__Password`, `AdminEmail`, `Anthropic__ApiKey`. The full list and
what each needs are in `PRODUCTION.md`; how a new one is added in `.claude/rules/deploy/settings.md`.

## The React app served by the API
`WebAppExtensions` in `VirtualBar.Api/Extensions` does it; the order is in `.claude/rules/backend/middleware.md`.
- `UseStaticFilesOfWebApp` is `UseDefaultFiles`, so `/` gets `index.html`, then `UseStaticFiles` with the caching:
  - Vite names each file under `/assets` after a hash of its content, so it is cached for a year
    (`public, max-age=31536000, immutable`);
  - `index.html` is never cached (`no-cache`), so a deploy reaches every browser;
  - the uploads and the files of `VirtualBar.Web/public` keep the default.
- `MapWebApp` is a fallback after the controllers. It answers every page route with `index.html`, never cached, so a
  deep link or a reload of `/product/:id` loads the app, and its router shows the page.
  - A page route is a path outside `/api` that is not a file: `{page:regex(^(?!api$)):nonfile}/{*rest:nonfile}`.
  - It takes only `GET` and `HEAD`, so a `POST` to a page is a 405.
  - `/api` is left out through the first segment, a parameter of its own (#229). Routing checks its regex against the
    controllers' literal `api` when it builds its tree, so the page route is no candidate for an `/api` path.
  - So an unknown `/api` route answers 404 whatever the method, and a known one with the wrong method 405, a `GET` too.
  - A catch-all over the whole path, as before #229, was a candidate there too. Routing chooses by method before it
    checks a regex, so a `POST` to an unknown route got the page route's 405, and a `GET` to a `POST` route a 404.
  - A missing file under `/uploads` or `/assets` stays a 404.
- Without a build in the web root, `index.html` is missing, so a page route answers 404 as before. That is the case
  for `dotnet run`, the HTTP tests' other hosts, and the E2E suite on the Vite dev server.
- `WebAppTests` pins all of it on a host whose web root holds a stand-in build (`.claude/rules/testing/http.md`).

## Locally: `docker-compose.yml`
- `db`: SQL Server 2025 (`mssql/server:2025-latest`) with its data in the `db-data` volume. It is healthy once
  `sqlcmd` answers.
  - 2025, not 2022, so that a backup of a development database on SQL Server Express 2025 restores into it: SQL Server
    never restores a backup of a newer version (#213). Azure SQL runs the newest engine anyway.
  - A `db-data` volume that SQL Server 2022 created is upgraded in place on the first start.
  - The CI service containers stay on 2022 (`.claude/rules/ci/workflows.md`); they start from a fresh database.
- `app`: the image, built from `Dockerfile` and tagged `virtualbar`. It starts once `db` is healthy, on
  `http://localhost:8080`, and its startup migrates and seeds the `VirtualBar` database.
  - The uploads live in the `uploads` volume at `/app/wwwroot/uploads`, so they survive a new container.
  - Its settings come from `.env` (gitignored), copied from `.env.example`. `DB_PASSWORD` and `JWT_KEY` are required.
  - Email confirmation is off unless `.env` sets SMTP and `REQUIRE_CONFIRMED_EMAIL=true`.
  - The price research (Claude) is off unless `.env` sets `ANTHROPIC_API_KEY` and `PRICE_RESEARCH=true`.
- `docker compose down --volumes` deletes the database and the uploads.

### Starting from a copy of the development data (#213)
The stack's database is a new one. To fill it with the development database instead, replacing everything in it:
1. Back up the development database with `COPY_ONLY` to a folder both SQL Server's service account and you can read:
   `sqlcmd -S localhost\SQLEXPRESS -E -C -Q "BACKUP DATABASE [VirtualBarDb] TO DISK = N'C:\Users\Public\Documents\VirtualBarDb.bak' WITH COPY_ONLY, INIT, FORMAT"`.
   SQL Server's own `Backup` folder is not readable by your account.
2. Stop the app (`docker compose stop app`), create `/var/opt/mssql/backup` in `virtualbar-db-1` as root, `docker cp`
   the file there and `chown` it to `mssql`.
3. Restore it as `VirtualBar` with `REPLACE`, moving `VirtualBarDb` and `VirtualBarDb_log` to `/var/opt/mssql/data/`,
   through `/opt/mssql-tools18/bin/sqlcmd` in the container with the `sa` password from `$MSSQL_SA_PASSWORD`.
4. `docker cp VirtualBar.Api/wwwroot/uploads/. virtualbar-app-1:/app/wwwroot/uploads/`, then `docker compose start app`.
   Its startup applies any newer migration.
5. Once the app runs, give the uploads to its user:
   `docker exec -u root virtualbar-app-1 sh -c 'chown -R "$APP_UID" /app/wwwroot/uploads'`.
   - `docker cp` leaves the files and the `bottles` folder to root, and the app runs as `$APP_UID`, so until then every
     new photo answers `500` (`Permission denied`).
   - It comes after the start because `docker exec` cannot reach a stopped container.
- The accounts come along with their passwords, but a login token of the development API does not work: `JWT_KEY`
  differs, so everyone logs in again.
- In Git Bash, set `MSYS_NO_PATHCONV=1` first, or it turns the container's `/var/opt/...` paths into Windows ones.

## In CI
The **Docker image** job of `ci.yml` builds the image on every PR and checks it with
`.github/scripts/check-docker-image.sh` (`.claude/rules/ci/workflows.md`). The script also works against
`docker compose up`.

## Known gaps
- Nothing pushes the image to a registry or deploys it yet.

## Related rules
- The middleware order: `.claude/rules/backend/middleware.md`.
- The CI job: `.claude/rules/ci/workflows.md`.
- The `WithWebApp` host: `.claude/rules/testing/http.md`.
