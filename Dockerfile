# VirtualBar as one image (#185): the API serves the React app's build from its web root.
#   docker build -t virtualbar .
# Running it, and every setting it needs: PRODUCTION.md ("Docker image"). To try it locally: docker-compose.yml.

# 1. The React app, built as the CI's Frontend job builds it.
FROM node:22-alpine AS web
WORKDIR /src
# The lockfile and both workspaces' package.json first, so the install is cached until a dependency changes.
COPY package.json package-lock.json ./
COPY VirtualBar.Web/package.json VirtualBar.Web/
COPY VirtualBar.Web.Tests/package.json VirtualBar.Web.Tests/
# Only the app's packages: the test workspace's Vitest and Playwright are not needed to build it.
RUN npm ci --workspace VirtualBar.Web --no-audit --no-fund
COPY VirtualBar.Web/ VirtualBar.Web/
RUN npm run build

# 2. The API, published in Release.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
# The project files first, so the restore is cached until a package changes.
COPY VirtualBar.Domain/VirtualBar.Domain.csproj VirtualBar.Domain/
COPY VirtualBar.Application/VirtualBar.Application.csproj VirtualBar.Application/
COPY VirtualBar.Infrastructure/VirtualBar.Infrastructure.csproj VirtualBar.Infrastructure/
COPY VirtualBar.Api/VirtualBar.Api.csproj VirtualBar.Api/
RUN dotnet restore VirtualBar.Api/VirtualBar.Api.csproj
COPY VirtualBar.Domain/ VirtualBar.Domain/
COPY VirtualBar.Application/ VirtualBar.Application/
COPY VirtualBar.Infrastructure/ VirtualBar.Infrastructure/
COPY VirtualBar.Api/ VirtualBar.Api/
RUN dotnet publish VirtualBar.Api/VirtualBar.Api.csproj --configuration Release --no-restore --output /app

# 3. The runtime: the API with the React app in its web root.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /app ./
COPY --from=web /src/VirtualBar.Web/dist ./wwwroot/
# The app writes the uploads into wwwroot/uploads and its log files into logs, as the image's non-root user.
RUN mkdir -p wwwroot/uploads logs && chown "$APP_UID" wwwroot/uploads logs
USER $APP_UID
ENV ASPNETCORE_ENVIRONMENT=Production
# The image's own default (ASPNETCORE_HTTP_PORTS): plain HTTP, TLS ends at the host's proxy.
EXPOSE 8080
ENTRYPOINT ["dotnet", "VirtualBar.Api.dll"]
