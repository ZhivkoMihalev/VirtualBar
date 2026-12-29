---
paths:
  - "VirtualBar.Api/Program.cs"
  - "**/*Seeder*"
  - "**/SeedData/**"
---

# Startup Behavior

First `Program.cs` checks the settings and refuses to start with a wrong one (`.claude/rules/deploy/settings.md`).

Then, on `dotnet run`:
1. Pending EF Core migrations are applied automatically (`MigrateAsync`).
2. If `AdminEmail` is configured, that user's `IsAdmin` flag is set to `true`.
3. `DistillerySeeder` tops up missing distilleries/category pairs (insert-only), then `ProductSeeder` tops up the
   product catalog from the embedded per-category `products.<category>.seed.json` files: insert-only by
   `CanonicalKey`, except that it gives an existing product with no year the year its seed row carries (#59,
   `.claude/rules/domain/catalog.md`). A key an admin edit retired counts as present, and a product an admin edited
   gets no year (#126).
4. Swagger/OpenAPI available at `/openapi/v1.json` (development only).
