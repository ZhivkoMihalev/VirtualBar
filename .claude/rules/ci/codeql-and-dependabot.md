---
paths:
  - ".github/**"
  - "**/package.json"
  - "**/*.csproj"
---

# CodeQL and Dependabot

## CodeQL
- Security scanning of C#, JS/TS and the workflows.
- It runs through GitHub's *default setup*, configured in the repository settings (Advanced Security → Code scanning),
  not in a workflow file.
- Findings appear in the Security tab and on PRs.

## Dependabot
`.github/dependabot.yml` opens **monthly** update PRs for:
- npm: one entry at the repo root, which covers both workspaces and the root lockfile;
- NuGet;
- GitHub Actions.

Minor + patch are grouped into one PR per ecosystem, majors separate — except `vite` and `@vitejs/*`, whose majors come
as one PR because neither installs without the other. Security updates are not bound to the schedule.

NuGet ignores version 11 and later of the packages tied to the .NET version: `Serilog.AspNetCore`,
`Microsoft.AspNetCore.*`, `Microsoft.EntityFrameworkCore.*`, `Microsoft.Extensions.*` and `Microsoft.Bcl.*` (#174).
- `Microsoft.Bcl.*` joined with #204, which references `Microsoft.Bcl.Cryptography` directly to lift a vulnerable
  version the JWT packages bring (`VirtualBar.Infrastructure.csproj`).
- The backend stays on .NET 10 (LTS) until the owner decides .NET 11 is stable; then the rule goes.
- `Serilog.AspNetCore` 11 (#168) brought the .NET 11 packages, which do not support the older target framework, and
  the test host crashed with a missing-method error in System.Text.Json.
- Not `Microsoft.*` as a whole: `Microsoft.NET.Test.Sdk` is not tied to the .NET version.
