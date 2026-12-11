# CLAUDE.md — GarmentsPOS conventions

Read before any change. Full design: `docs/PROJECT_ARCHITECTURE.md`, `docs/DATABASE_DESIGN.md`, `docs/BUSINESS_WORKFLOWS.md`, `docs/ROLE_PERMISSIONS.md`, `docs/DEVELOPMENT_ROADMAP.md`. Task status: `TASK_BACKLOG.md`.

## Stack
.NET 10 LTS · ASP.NET Core MVC + Razor · EF Core 10 · ASP.NET Core Identity · SQL Server 2022 · Bootstrap 5 + custom tokens · Chart.js · Lucide · xUnit.

## Layout
Solution `GarmentsPOS.slnx`: `src/GarmentsPOS.{Domain,Application,Infrastructure,Web}`, `tests/GarmentsPOS.{UnitTests,IntegrationTests}`. Package versions live only in `Directory.Packages.props` (no `Version=` in .csproj). Architecture tests in `tests/GarmentsPOS.UnitTests/Architecture` fail if a project reference breaks the layering. Dependencies point inward: Web → Infrastructure → Application → Domain.

## Rules
- Controllers are thin: bind ViewModel → call Application service → map `Result<T>` to view/JSON. No `AppDbContext` in controllers.
- No generic repository. Services use `IApplicationDbContext`; reads use `AsNoTracking()` + `Select` projections + paging.
- **`StockService` is the only code that writes `StockBalances`**, and every change writes a `StockTransaction`.
- Money is `decimal` (18,2; costs 18,4). Quantities are `int`. Timestamps are UTC; business dates use `IBusinessCalendar` (Asia/Dhaka). Never `DateTime.Now`.
- Server recomputes all prices, discounts and totals. Never trust client values for money or permissions.
- Multi-table stock/money writes run in one DB transaction; process lines ordered by `VariantId`.
- Financial records are never deleted: cancel, void or reverse.
- Every action has `[Authorize(Policy = Permissions.…)]`; every POST validates antiforgery. Supplier data is filtered by the claim's `SupplierId`; mismatches return 404.
- Expected business failures → `Result.Fail(...)`; exceptions are for bugs.
- No hard-coded dashboard figures, no placeholder buttons, no colours outside `tokens.css`.
- New packages only if listed in PROJECT_ARCHITECTURE §7 or justified in the PR.

## Naming
PascalCase types/methods, `_camelCase` private fields, `Async` suffix, `*Service`, `*ViewModel`, `*Dto`, enum statuses stored as strings. Document numbers: `INV-`, `PO-`, `GRN-`, `SR-`, `PR-`, `PAY-`, `EXP-`, `ADJ-` + `yyyy-` + 6 digits.

## Workflow
Branch `claude/<feature>` from latest `develop` → commit (conventional commits) → `dotnet build` + `dotnet test` → PR to `develop`. Never push to `main`/`develop`, never force-push, never merge. Update `DEVELOPMENT_PROGRESS.md`, `TASK_BACKLOG.md`, `DAILY_DEVELOPMENT_LOG.md`, `GITHUB_DELIVERY_LOG.md` with each task.

## Local commands
```bash
docker run -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='<dev password>' -p 1433:1433 -d mcr.microsoft.com/mssql/server:2022-latest
dotnet user-secrets set "ConnectionStrings:Default" "<connection string>" --project src/GarmentsPOS.Web
dotnet ef database update --project src/GarmentsPOS.Infrastructure --startup-project src/GarmentsPOS.Web
dotnet build GarmentsPOS.slnx
dotnet test --solution GarmentsPOS.slnx   # xUnit v3 on Microsoft Testing Platform (see global.json)
dotnet run --project src/GarmentsPOS.Web
```
