# GarmentsPOS — Project Architecture

> Status: **Approved by owner 2026-12-11** · Prepared 2026-12-11 (Asia/Dhaka)
> Related: [DATABASE_DESIGN.md](DATABASE_DESIGN.md) · [BUSINESS_WORKFLOWS.md](BUSINESS_WORKFLOWS.md) · [ROLE_PERMISSIONS.md](ROLE_PERMISSIONS.md) · [DEVELOPMENT_ROADMAP.md](DEVELOPMENT_ROADMAP.md)

## 1. Starting point (inspection findings)

| Item | Finding |
|---|---|
| Repository | `trrahad007/GarmentsPOS`, branches `main` and `develop`, both at the single commit `2589cd9 first commit` |
| Contents | `README.md` only (`# GarmentsPOS`). No solution, projects, config, migrations or CI |
| Open PRs / Actions | None |
| Local .NET SDK | Owner confirmed .NET 10 SDK and Docker Desktop are installed on the development Mac (2026-12-11). Cloud workspace uses .NET SDK 10.0.116 |
| Database | No configuration exists. The development machine is a Mac, so SQL Server must run in Docker (see §9 risks) |

This is a greenfield build. Nothing is being replaced.

## 2. Key decisions

| # | Decision | Why |
|---|---|---|
| D1 | **.NET 10 (LTS)**, ASP.NET Core MVC + Razor, EF Core 10, ASP.NET Core Identity, SQL Server | .NET 10 is the supported LTS line; .NET 8 and 9 reached end of support in November 2026. If the Mac only has an older SDK, install .NET 10 rather than targeting an unsupported runtime |
| D2 | **Modular monolith in 4 projects** (Domain, Application, Infrastructure, Web) + 2 test projects | Business rules (stock, payments, returns) must be unit-testable without a web host or database. Four projects is the smallest split that gives this; feature folders inside each project keep modules cohesive |
| D3 | **No generic repository.** Application services use `IApplicationDbContext` (EF Core `DbSet`s) directly | EF Core already is a unit-of-work + repository. A generic repository would hide `Include`, projections, `ExecuteUpdate` and transactions, which this system depends on |
| D4 | **MVC Areas per role**: `Admin`, `Manager`, `Sales`, `Inventory`, `Supplier` | Each role gets its own dashboard, navigation and layout; area-level `[Authorize]` gives defence in depth. Shared features (e.g. product lookup) live in Application services and are reused, not duplicated |
| D5 | **Permission-based authorization** (policies named after permissions, mapped to roles in code) | Roles stay the user-facing concept, but checks read `Permissions.Sales.Cancel` instead of `Roles = "Manager,Admin"` scattered everywhere. Moving the mapping to the database later is a contained change |
| D6 | **Stock ledger + balance table** with atomic conditional updates and `rowversion` | Every movement is an immutable `StockTransaction`; `StockBalances` is the fast current quantity. See DATABASE_DESIGN §5 |
| D7 | **Server is the source of truth for money.** The POS client sends variant IDs, quantities and requested discounts; the server re-prices, re-validates and computes totals | Required by "do not trust client-side data for prices, discounts, totals" |
| D8 | **Result objects for expected failures, exceptions for bugs** | `Result<T>` for "insufficient stock", "PO not approvable" etc. (shown as form/toast errors). Unexpected exceptions go to central middleware, are logged with a correlation ID, and never leak stack traces |
| D9 | **Front-end assets vendored into `wwwroot/lib`** (Bootstrap 5, Chart.js, Lucide, Inter font) via LibMan; no Node build | Keeps the toolchain .NET-only and beginner-maintainable |
| D10 | **Exports:** printable HTML + print CSS for invoices and reports (browser "Save as PDF"); **ClosedXML** for Excel | Avoids a server-side PDF engine and its licensing until it is genuinely needed |
| D11 | **AI assistant is an optional, feature-flagged module** using a fixed set of server-side "business tools"; the model never writes SQL | Prevents data leakage and fabricated figures. Disabled when no API key is configured |
| D12 | **All timestamps stored as UTC** (`datetime2`); business-day boundaries and display use `Asia/Dhaka` via one `IClock`/`IBusinessCalendar` service | "Today's sales" must mean the Dhaka business day, and tests need a controllable clock |

## 3. Solution structure

```
GarmentsPOS.slnx                       # .NET 10 XML solution format
├── global.json                        # SDK 10.0.1xx, Microsoft Testing Platform runner
├── Directory.Build.props              # net10.0, nullable, warnings as errors
├── Directory.Packages.props           # central package versions (pinned to the 10.x line)
├── src/
│   ├── GarmentsPOS.Domain/            # no external dependencies
│   │   ├── Common/                    # BaseEntity, AuditableEntity, ISoftDeletable, Money helpers
│   │   ├── Catalog/                   # Product, ProductVariant, Category, Brand, Size, Color ...
│   │   ├── Inventory/                 # Warehouse, StockBalance, StockTransaction, Rejection ...
│   │   ├── Purchasing/                # PurchaseOrder, GoodsReceipt, PurchaseReturn ...
│   │   ├── Sales/                     # Sale, SaleLine, SalesReturn ...
│   │   ├── Finance/                   # Payment, PaymentAllocation, Expense, CashRegisterSession ...
│   │   ├── People/                    # Employee, Customer, Supplier
│   │   ├── Administration/            # AuditLog, Notification, Setting, DocumentSequence
│   │   └── Enums/                     # statuses, transaction types
│   │
│   ├── GarmentsPOS.Application/       # depends on Domain (+ EF Core abstractions)
│   │   ├── Common/                    # Result<T>, PagedResult<T>, ICurrentUser, IClock, IApplicationDbContext
│   │   ├── Security/                  # Permissions constants, role→permission map
│   │   └── Features/
│   │       ├── Catalog/               # ProductService, VariantService, DTOs
│   │       ├── Purchasing/            # PurchaseOrderService, GoodsReceiptService, PurchaseReturnService
│   │       ├── Inventory/             # StockService (the ONLY writer of stock), AdjustmentService, TransferService
│   │       ├── Sales/                 # CheckoutService, SaleQueryService, SalesReturnService, PricingCalculator
│   │       ├── Finance/               # PaymentService, CashRegisterService, ExpenseService, BalanceQueries
│   │       ├── SupplierPortal/        # supplier-scoped queries and actions
│   │       ├── Reports/               # read-only report queries
│   │       ├── Dashboards/            # per-role aggregate queries
│   │       ├── Administration/        # users, employees, settings, audit queries
│   │       └── Assistant/             # optional AI tools (feature-flagged)
│   │
│   ├── GarmentsPOS.Infrastructure/    # depends on Application
│   │   ├── Persistence/               # AppDbContext, EntityTypeConfigurations, Migrations, Interceptors
│   │   ├── Identity/                  # ApplicationUser, ApplicationRole, claims factory
│   │   ├── Seeding/                   # idempotent role/user/demo data seeders
│   │   ├── Numbering/                 # DocumentNumberGenerator (INV-, PO-, GRN- ...)
│   │   ├── Files/                     # local file storage for product images / inspection evidence
│   │   └── Exports/                   # ClosedXML Excel writer
│   │
│   └── GarmentsPOS.Web/               # depends on Application + Infrastructure (composition root)
│       ├── Areas/{Admin,Manager,Sales,Inventory,Supplier}/{Controllers,Views,ViewModels}
│       ├── Controllers/               # Account, Home (role redirect), Error, Notifications
│       ├── Authorization/             # PermissionPolicyProvider, handlers, SupplierScope handler
│       ├── Middleware/                # exception handling, correlation ID
│       ├── ViewComponents/            # Sidebar, TopBar, NotificationBell, StatCard
│       ├── Views/Shared/              # _AppLayout, _PosLayout, _AuthLayout, partials (_DataTable, _Pagination, _ConfirmModal, _StatusBadge, _EmptyState ...)
│       └── wwwroot/{css,js,lib,images,uploads}
│
└── tests/
    ├── GarmentsPOS.UnitTests/         # domain rules, pricing, services against fakes/in-memory SQLite where safe
    └── GarmentsPOS.IntegrationTests/  # WebApplicationFactory + real SQL Server (Testcontainers)
```

Dependency rule: `Web → Infrastructure → Application → Domain`. Domain references nothing. Controllers never touch `AppDbContext` directly.

## 4. Request flow

```
Browser ──► Controller (thin: bind ViewModel, check ModelState, call service, map result)
              │  [Authorize(Policy = Permissions.X)] + antiforgery on every POST
              ▼
         Application service ──► IApplicationDbContext (EF Core)
              │   • validates input against business rules
              │   • opens a DB transaction for multi-table writes
              │   • calls StockService / PaymentService / DocumentNumberGenerator
              ▼
         Result<T> ──► Controller ──► View / JSON (POS) + toast message
```

- **Reads** use `AsNoTracking()` + `Select` projections into DTOs, with server-side paging (`PagedResult<T>`; default page size 25).
- **Writes** that touch stock or money run inside `IDbContextTransaction` at `ReadCommitted` with targeted row locking (see DATABASE_DESIGN §5).
- **Auditing**: an EF Core `SaveChangesInterceptor` stamps `CreatedAt/By`, `UpdatedAt/By`, converts deletes of `ISoftDeletable` entities into soft deletes, blocks deletes of financial entities, and writes `AuditLogs` rows with changed values.

## 5. Cross-cutting concerns

| Concern | Approach |
|---|---|
| Validation | DataAnnotations on ViewModels (client + server) **and** rule checks in services. Services never trust a ViewModel |
| Errors | `UseExceptionHandler` → custom middleware: logs with correlation ID, returns friendly error view or RFC 7807 ProblemDetails for AJAX |
| Logging | Built-in `ILogger` with structured message templates; console + rolling file in development. No extra logging package initially |
| Configuration | `appsettings.json` (non-secret), `appsettings.Development.json`, **User Secrets** for the dev connection string and AI key, environment variables in production |
| Security headers | HSTS (non-dev), `X-Content-Type-Options`, `Referrer-Policy`, a CSP restricted to self-hosted assets |
| Cookies | `HttpOnly`, `Secure`, `SameSite=Lax`, 8-hour sliding expiry for staff, lockout after 5 failed logins |
| Concurrency | `rowversion` on `StockBalances`, `PurchaseOrders`, `Sales`, `CashRegisterSessions`; conflicts surface as "record changed, reload" |
| Time | `IClock` (UTC now) + `IBusinessCalendar` (Dhaka day ranges) injected everywhere; never `DateTime.Now` in business code |
| Files | Uploads stored as `{folder}/{guid}.{ext}` behind `IFileStorage` (Infrastructure `LocalFileStorage`; root `FileStorage:RootPath`, default `App_Data/uploads` under the content root, outside wwwroot). Type is decided by the file's first bytes (JPEG/PNG/WebP), size capped, keys validated before any disk access. All files, product photos included, are sent by authorized controllers, never as static files |

## 6. UI architecture

- **Three layouts**: `_AppLayout` (sidebar + top bar, all back-office pages), `_PosLayout` (full-screen checkout, no sidebar), `_AuthLayout` (login, reset, access denied).
- **Design tokens** in `wwwroot/css/tokens.css` as CSS custom properties using the official palette (`--gp-navy: #172B4D`, `--gp-blue: #2563EB`, …). `app.css` builds components on the tokens and overrides Bootstrap variables, so pages never hard-code colours.
- **Navigation** is generated from a single menu definition filtered by the current user's permissions (the `Sidebar` ViewComponent). Hiding a link is cosmetic; the endpoint is still protected.
- **Reusable partials**: page header + breadcrumb, stat card, filter bar, data table, pagination, status badge, empty/loading/error states, confirm modal, toast host.
- **POS screen**: a vanilla JS module (`pos.js`) holding the cart in memory, calling JSON endpoints for search/barcode lookup/price preview and posting a checkout command. Keyboard-first: `F2` search, `F4` customer, `F8` payment, `F9` complete sale, `Esc` cancel dialog; barcode scanner input is detected as fast keystrokes ending in `Enter`.
- **Charts**: Chart.js fed by JSON endpoints that reuse the dashboard query services; no chart is ever rendered with hard-coded data.

## 7. Packages (complete list for v1)

| Project | Package | Purpose |
|---|---|---|
| Infrastructure | `Microsoft.EntityFrameworkCore.SqlServer` | Database provider |
| Infrastructure | `Microsoft.AspNetCore.Identity.EntityFrameworkCore` | Identity stores |
| Web | `Microsoft.EntityFrameworkCore.Design` | Migrations tooling |
| Infrastructure | `ClosedXML` | Excel export (added in RPT-06: 0.105.1, MIT; it pulls SixLabors.Fonts 1.0.0, Apache-2.0 — later SixLabors versions use a different licence, so check before raising it) |
| Application | `Microsoft.Extensions.DependencyInjection.Abstractions` | `AddApplication()` registration without an ASP.NET Core dependency |
| Tests | `xunit.v3`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`, `coverlet.collector` | Test framework (xUnit v3 on Microsoft Testing Platform, opted in via `global.json`) |
| Application | `Microsoft.EntityFrameworkCore` | `DbSet` / `DatabaseFacade` on `IApplicationDbContext` (no provider dependency) |
| Web | `Microsoft.EntityFrameworkCore.Design` (private) | `dotnet ef` design-time support; tool pinned in `dotnet-tools.json` |
| IntegrationTests | `Microsoft.AspNetCore.Mvc.Testing`, `Testcontainers.MsSql` | In-process host + real SQL Server for concurrency tests |
| UnitTests | `Microsoft.EntityFrameworkCore.Sqlite` | Fast relational tests for query logic only (never for concurrency) |

Versions are pinned centrally in `Directory.Packages.props`. Microsoft packages stay on **10.x**: the 11.x releases target .NET 11 (STS) and are incompatible with `net10.0`.

Deliberately **not** used: AutoMapper (explicit projections are clearer), MediatR (services are enough), FluentValidation, FluentAssertions (v8 licence change), a generic repository, a SPA framework.

## 8. Environments and CI

- **Development**: SQL Server 2022 in Docker (`mcr.microsoft.com/mssql/server:2022-latest`), connection string in User Secrets, `dotnet ef database update`, seeders run automatically in Development only.
- **CI (GitHub Actions)**: on PRs to `develop` — restore, build with warnings-as-errors for new code, unit tests, integration tests against a SQL Server service container.
- **Branching**: feature branches `claude/<feature>` → PR to `develop`; `develop` → `main` releases are owner-controlled.

## 9. Technical risks

| Risk | Impact | Mitigation |
|---|---|---|
| Scope vs. deadline (16 modules by 2027-01-04, ~24 days) | High | Roadmap marks must-have vs. stretch. Correct stock/money flows come before breadth |
| SQL Server on an Apple-silicon Mac | Medium | Docker image runs under emulation; if unusable, use a remote dev SQL Server or Azure SQL. SQLite is **not** a substitute for the app database because concurrency behaviour differs |
| Local workspace disk space | Medium | The local shell needs ~17 GB free; meanwhile work runs in the cloud workspace and is delivered via GitHub |
| Overselling under concurrent checkouts | High | Atomic conditional `ExecuteUpdate` + `CHECK (QuantityOnHand >= 0)` + integration tests with parallel checkouts (`CheckoutDatabaseTests`, POS-07: last units, multi-item carts in any order, repeated checkout key) |
| Duplicate invoice numbers | High | `DocumentSequences` row locked with `UPDLOCK` inside the sale transaction + unique index on `InvoiceNumber` |
| Rounding drift in discounts / VAT | Medium | One `PricingCalculator`, `decimal` everywhere, `MidpointRounding.AwayFromZero` to 2 dp at line level, documented proration of invoice discounts |
| Dashboard aggregation slowing as sales grow | Medium | Covering indexes on `Sales(SaleDate, Status)` and `SaleLines(VariantId)`; daily summary table only if measured slow |
| Supplier data leakage (IDOR) | High | Supplier ID taken from the authenticated user's claim, never from the URL; every supplier query filtered in the service layer; dedicated integration tests |
| AI assistant exposing data / inventing numbers | Medium | Tool-based design, per-role tool list, answers must cite tool output, logged in `AIQueryLogs`; module off by default |

## 10. Owner decisions (2026-12-11: all recommended defaults accepted)

1. **VAT**: Are prices VAT-inclusive, and what rate? *Decided: configurable, prices tax-inclusive, rate 0% until set.*
2. **Discount limits**: Maximum discount a Sales Employee may give without manager override? *Decided: 10% per line / per invoice, configurable.*
3. **Credit sales**: May named customers leave a due balance? *Decided: yes for registered customers up to a configurable credit limit; never for walk-in.*
4. **Return window**: *Decided: 7 days from sale; beyond that requires Manager approval.*
5. **Self-approval**: May a Manager approve a PO they created? *Decided: allowed but audited; setting `RequireIndependentPoApproval` (off).*
6. **Warehouses**: One shop or several locations? *Decided: multi-warehouse schema, seeded with "Main Store" (sellable) and "Back Store" (non-sellable); transfers are a stretch feature.*
7. **Costing method**: *Decided: moving weighted-average cost per variant, snapshot onto each sale line for profit reports.*
