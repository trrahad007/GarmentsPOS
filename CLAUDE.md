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

## Persistence building blocks (FND-03)
- Base types in `Domain/Common`: `Entity`, `AuditableEntity` (`IAuditable`), `ISoftDeletable`, `IFinancialRecord`.
- `AuditSaveChangesInterceptor` stamps `IAuditable`, turns deletes of `ISoftDeletable` into soft deletes, throws on deleting `IFinancialRecord`, and writes `AuditLogs` in the same transaction (it opens one if the caller has none). Do not enable `EnableRetryOnFailure`: services own their transactions.
- Soft-deleted rows are hidden by the named query filter `AppDbContext.SoftDeleteFilter`.
- Conventions: decimals (18,2) by default, DateTime as `datetime2(3)` UTC, enums as strings (max 30). `SqlServerModelTests` fails on unmapped precision, unbounded strings or missing migrations.
- Time: inject `IClock` / `IBusinessCalendar`; tests use fakes.

## Identity (FND-04)
- `ApplicationUser` (Infrastructure/Identity) links to an `Employee` **or** a `Supplier` (check constraint), has `IsActive` and `MustChangePassword`. Role names: `Application/Security/Roles`.
- `ApplicationSignInManager` refuses inactive users and invalidates their sessions at the next security-stamp check (5 min).
- Password/lockout policy lives only in `IdentitySetup`; cookie settings only in `Web/Security/AuthenticationSetup`.
- Audit log: `PasswordHash` is redacted; stamps, `AccessFailedCount`, `LastLoginAt` are never logged. Values are compared, so "mark everything modified" updates log only real changes.
- Integration tests use `GarmentsWebApplicationFactory` (environment `Testing`).

## User management (PPL-04)
- `IUserAdministration` (Application/Features/Accounts) implemented by Infrastructure `UserAdministration` over `UserManager`; each method checks `users.view`/`users.manage` itself. Pages `Admin/Users` (list, details, form, reset password, activate/deactivate, unlock); Admin only.
- Rules: every role except Admin needs a current employee (one login per employee); Supplier logins need an active supplier (no employee); nobody changes their own role, deactivates themselves or resets their own password here; the last active Admin can't be deactivated or demoted; edits carry Identity's `ConcurrencyStamp` (stale → `user.stale`). New and reset passwords are temporary (`MustChangePassword`). Role/link changes, deactivation and resets renew the security stamp (sessions end within 5 minutes). Resets write `UserActivity.PasswordReset` and never echo the password.

## Authorization (FND-05)
- Deny-by-default: endpoints need a signed-in user unless `[AllowAnonymous]`. Protect actions with `[Authorize(Policy = Permissions.X.Y)]`; never `Roles = "…"`.
- New permission → add a constant in `Permissions`, grant it in `RolePermissionMap`, update docs/ROLE_PERMISSIONS.md. New area → add it to `AreaAuthorizationConvention.AreaRoles`.
- In services use `ICurrentUser` (`HasPermission`, `EmployeeId`, `SupplierId`) for resource-level checks; supplier queries always filter by `ICurrentUser.SupplierId`.
- `AuthorizationMatrixTests` (QA-01) calls every MVC GET/POST endpoint as every role and expects refusal exactly when the area guard or a policy (via `RolePermissionMap`/`AnyPermissionPolicies`) says so. A new endpoint is covered automatically; if it fails, the code or the permission map is wrong — don't special-case the test.

## Results, accounts and UI basics (FND-06)
- `Application/Common/Results/Result` (`Result`, `Result<T>`, `Error`) for expected failures; controllers turn errors into `ModelState` messages.
- `IAccountService` (Infrastructure `AccountService`) owns sign-in/out and password change; it never reveals whether a user exists, and reveals "deactivated" only for a correct password.
- Antiforgery is validated globally (`AutoValidateAntiforgeryTokenAttribute`); forms need no per-action attribute.
- Styles: `wwwroot/css/tokens.css` (all colours/sizes), `base.css` (elements, `.gp-input`, `.gp-button`, `.gp-alert`), `auth.css` (sign-in screens). Inter is self-hosted in `wwwroot/fonts/inter` (OFL). No external CDNs.
- End-to-end tests: `SqliteWebApplicationFactory` (real app, in-memory SQLite) + `HtmlForms` helpers.

## Errors, headers and paging (FND-07)
- Don't catch exceptions to hide them: `GlobalExceptionHandler` logs once with the correlation ID and returns the friendly error page (browsers) or problem JSON (scripts). `DbUpdateConcurrencyException` becomes 409.
- Every response carries `X-Correlation-ID`; logs, audit rows and error pages show the same ID.
- CSP allows only same-origin scripts, styles, fonts and images: **no inline `style=""`, no inline `<script>`, no CDNs** (a test checks pages). Development uses report-only CSP.
- Lists: `query.OrderBy(...).Select(dto).ToPagedResultAsync(new PageRequest(page, size))`; unordered queries throw.
- No query per row: load what a loop needs in one query before it (dictionary by id). `QueryCountTests` (QA-04) measures list pages and reports with few and many rows and fails if the SQL command count grows; add new list pages to it. Date columns that reports or lists filter or sort on need an index (DATABASE_DESIGN §6).

## Numbering and seeding (FND-08)
- Document numbers: inject `IDocumentNumberGenerator` and call `NextAsync(DocumentType.X)` **inside** the transaction that saves the document. Never build numbers yourself.
- New demo data goes into `DevelopmentDataSeeder` (Development only, idempotent by natural key). Reference/lookup data needed in every environment gets its own seeder called from `DatabaseInitializer`.

## Theme and till layout (UI-07)
- Accent is Indigo (`--gp-accent`, `--gp-accent-hover`, `--gp-accent-soft`, `--gp-on-accent`; the old `--gp-blue` names are gone). Every colour, shadow and overlay is a token; `tokens.css` holds a dark palette under `@media screen { :root[data-theme="dark"] }` (print stays light). Use tokens only, never literal colours, or the dark theme breaks.
- `wwwroot/js/theme.js` loads in `<head>` of every layout except `_PrintLayout`, sets `data-theme`/`data-bs-theme` from localStorage or the system, and handles `[data-gp-theme-toggle]` (partial `_ThemeToggle`); it fires `gp:themechange` (charts redraw). Elements in the always-dark sidebar and sign-in panel use `--gp-sidebar-*`.
- The POS uses `_PosLayout` (full screen, no sidebar; sections `PosBar`, `PosBarEnd`). `pos.js` sends no prices; dialogs are native `<dialog>` (Esc closes); shortcuts F2 scanner, / search, F9 charge/confirm, Enter next sale. Product search filters: `PosSearch` (term, category, item group, in stock). Customers can be added from the till via `POST /People/Customers/quick` (`customers.manage`).
- Script confirmations: `await gp.confirm(question, action, tone)` (shared dialog in app.js); forms keep `data-gp-confirm`.

## Visual direction (UI-08)
- Neutrals are a warm graphite ramp (light and dark); the only chrome accent is dyed indigo `--gp-accent`. Colour belongs to content (charts, product colours, the swing tag), not to backgrounds, badges or buttons. Dark mode is graphite, never navy.
- Type: weights 400/500, 600 only for headings; no 700+, no uppercase tracked labels, negative tracking only at ≥ 24px. Icons 18px, stroke 1.5, in the text colour.
- Signature: SKUs, style codes and document numbers render in `<code>` (mono, `--gp-font-mono`), like swing-tag print. Linked numbers keep the link colour.
- Radius by size: controls 8, cards 10–12, dialogs 16; full rounding only for dots, avatars and the switch. Counts and stock are quiet text (status dot when low/out), not pills. No hover scaling, looping animation or width transitions.
- Moments: the kraft swing tag on sign-in (`_SwingTag`, `--gp-tag-*`), the folded-cloth stack for till items without a photo (`pos.js` `photo()`, `.gp-folds`, `--gp-fold-*`), the main dashboard chart (`gp-grid--lead`/`--side`, one accent series; `charts.js` tone `ink` for the second). In `.gp-figures` the first figure leads.

## Application shell (UI-01/02/05/06)
- Back-office views use `_AppLayout` (set by `Areas/_ViewStart.cshtml`); set `ViewData["Title"]`, optional `ViewData["Subtitle"]`, `ViewData["Breadcrumbs"] = new List<Breadcrumb>{…}`, and `@section PageActions`.
- New page → add a `NavItem` to `Web/Navigation/NavigationMenu` with its permission. Never link to a page that doesn't exist yet.
- Icons: `<icon name="store" />` (sprite; add names in `tools/build-icon-sprite.py` and rebuild).
- Toasts: `this.ToastSuccess("Saved.")` in controllers; `gp.toast("success", "…")` in JS.
- Components: `.gp-panel`, `.gp-figures`/`.gp-figure`, `.gp-table`, `.gp-badge--*`, `.gp-details`, `_EmptyState` partial. Dashboards show only real data.

## Lists, forms and catalog (CAT-01, UI-04)
- List pages: `_SearchBar` (GET `q`), `PagedResult` + `_Pager` (`.ToPageInfo()`), `_EmptyState`, row actions in `.gp-row-actions`.
- Destructive or important POST forms (or, for forms with several `formaction` buttons, the button) get `data-gp-confirm="Question?"` optional `data-gp-confirm-action="Remove"`, and `data-gp-confirm-tone="primary"` when the action is positive (the button is red otherwise); the shared dialog in `_AppLayout` asks before submitting.
- View-model properties that come from the route (kind, id) are `[BindNever]`: a URL segment must never bind into the form model.
- Relationships whose parent is soft-deletable use `DeleteBehavior.ClientNoAction` (the database still refuses real deletes); `Restrict` makes EF touch tracked children when the parent is "removed".
- Don't put provider-specific SQL (e.g. SQL Server `LIKE '[0-9]'`) in check constraints: tests run on SQLite. Validate formats in the service.
- Catalog lookups (`ItemGroup`, `Category`, `Brand`, `Size`, `Color`) share `CatalogLookup` (name, active, soft delete); `CatalogSetupService` validates and saves them. Starter data: `ReferenceDataSeeder` (all environments, never recreates removed entries).

## Products and variants (CAT-02/03)
- `ProductService` owns products and variants. SKUs come from `ProductCodes.Sku` (`{StyleCode}-{ColourCode}-{SizeCode}`); style codes, SKUs and barcodes are checked with `IgnoreQueryFilters()` because removed rows keep them reserved.
- Selling-price changes require `catalog.prices.edit`, checked in the service (inventory officers hold `catalog.variants.manage` only).
- Optimistic concurrency: implement `IConcurrencyVersioned` (Guid `Version`, mapped `IsConcurrencyToken()`); the interceptor renews it on every save. Forms post the version back and the service refuses stale edits.
- Money in views: `Money.Format` (`Web/Formatting`). Header buttons go in `@section PageActions` (wrapped in `.gp-page-actions`).
- Photos (CAT-04): `ProductImageService` (`catalog.manage` checked in the service for add/main/remove): JPEG/PNG/WebP recognised by first bytes (`ImageFiles.Detect`), ≤ 2 MB, ≤ 8 per product, colour must be one of the product's variant colours; first photo is the main one; removal deletes row then file. Files go through `IFileStorage` (`LocalFileStorage`, keys `{folder}/{guid}.{ext}`, root `FileStorage:RootPath`, default `App_Data/uploads`) and are sent only by `ProductImagesController.Show` (`catalog.view`), never as static files. Lists pick the main photo inside their projection (no extra query). Tests: `InMemoryFileStorage` (unit), `SqliteWebApplicationFactory.UploadsPath` (integration).
- Lookup removal checks product usage (`CatalogSetupService.InUseByProductsAsync`); stock and sales checks join product/variant removal when INV and POS exist.

## Stock ledger (INV-01)
- Move stock only through `StockService.IncreaseAsync` / `DecreaseAsync(new StockMovement(variantId, warehouseId, qty, StockTransactionType.X, StockSourceType.Y, sourceId, lineId, unitCost))`. Open the transaction that saves your document first (the service throws without one), go through lines ordered by `VariantId`, and roll back if any line returns `stock.insufficient`.
- Each call saves the context (your pending changes too); nothing is final until you commit.
- `LedgerReconciliationTests` (QA-03) runs one shop day through every stock and money flow with the real services and checks the health check plus hand-worked balances (stock per warehouse, customer due, supplier owed, drawer). A new flow that moves stock or money should get a step there.
- `StockTransaction` is `IAppendOnly`: never update or delete it; correct mistakes with a reversing movement. `StockWriterTests` fails if any other file writes `StockBalances`/`StockTransactions`.
- Warehouses `MAIN` (default, sellable) and `BACK` come from `ReferenceDataSeeder`.
- Opening stock: `OpeningStockService` (permission `inventory.opening`, Admin/Manager). Allowed until the first `Sale` movement, once per variant and warehouse; unit costs update `ProductVariant.AverageCost` (weighted across warehouses). Demo catalog + stock: `DemoCatalogSeeder` (Development only, idempotent by style code).
- Stock reads: `StockQueryService` (by product, product grid, movements, low stock, dashboard summary). "Low" = on hand ≤ reorder level; only active variants of active products count. Total money in memory (SQLite can't `SUM` decimals). User names for ledger rows come from `IUserNames` (Infrastructure).
- Several menu items may share a controller (Stock / Low stock / Stock movements): the sidebar marks the exact action, else the controller's first item.
- Table cells with actions stay real cells: `.gp-row-actions` lines children up inline (never `display: flex` on a `<td>`). Don't use `asp-validation-summary="All"`: its hidden `<li style>` breaks the CSP; render errors in a list by hand.

## Stock adjustments (INV-05)
- `StockAdjustmentService` (Application/Features/Inventory): `CreateAsync` (`inventory.adjust.request`; lines by SKU or barcode, signed change, one line per variant; Found = in only, Damage/LossOrTheft = out only; take-outs ≤ on hand; `ADJ-` number in the transaction; managers notified with a link), `ApproveAsync`/`RejectAsync` (`inventory.adjust.approve`, never the requester, version-checked). Approval saves the status first (claims the version), then `StockService.Increase/DecreaseAsync(AdjustmentIn/Out, StockSourceType.StockAdjustment)` by `VariantId` at the current `AverageCost`, rolling back on `stock.insufficient`; damaged lines with a `RejectionReasonId` also add `Rejections` (source `StockAdjustment`).
- Pages: `Inventory/Adjustments` (any-of policy `AnyPermissionPolicies.StockAdjustments`). `Money.Format` shows negatives as `−৳280.00`.

## Stock transfers (INV-06)
- `StockTransferService` (Application/Features/Inventory, permission `inventory.transfer`): `CreateAsync` posts on save (`TRF-` number, lines by SKU or barcode via `VariantCodes.ResolveAsync`, two different active warehouses); `PostAsync` moves every (variant, warehouse) row in that order, out of the source and into the destination, at the current `AverageCost` (unchanged), rolling back on `stock.insufficient`. `ReverseAsync` makes one transfer back (`ReversesTransferId`); reversals can't be reversed. Opposite-direction races are tested on SQL Server (`TransferDatabaseTests`).
- Pages: `Inventory/Transfers` (list by warehouse, "Move stock", details with "Move everything back").

## People (PPL-01)
- Area `People` (Admin, Manager, InventoryOfficer). Suppliers: `SupplierService`; codes `SUP-####` from `NextCodeAsync` (highest ever + 1, removed rows included), fixed once created; names unique among current suppliers.
- A login's usability is `AccountStatus.IsActiveAsync` (user active, and for portal logins the supplier active and not removed); `ApplicationSignInManager` and `AccountService` both use it. Identity data reaches Application through small interfaces (`IUserNames`, `IPortalAccounts`).
- Customers (PPL-02): `CustomerService` — codes `CUS-####` (like suppliers); phone uniqueness by `Customer.PhoneKey` (`ContactFormat.PhoneKey`: digits, +880 → 0; filtered unique index among current customers); credit-limit changes need `customers.creditlimit.edit`, checked in the service (others keep the current value). `LookupAsync` (active only, exact phone first) feeds `/People/Customers/lookup`. `DeleteAsync` must refuse customers with sales/payments once those exist. Phone/email rules: `Application/Common/Validation/ContactFormat`. Sales staff are in the People area for customers only.
- Employees (PPL-03): `EmployeeService` — codes `EMP-####` (like suppliers), joining date not in the future, national ID 10–17 digits and shown in full only with `employees.manage` (masked to the last four otherwise); removal refused with a login or sales/register/held-sale history. `AccountStatus.IsActiveAsync` also refuses staff logins whose employee is Resigned, Terminated or removed (`EmploymentStatuses.CanSignIn`: Active, OnLeave). Logins per employee come from `IStaffAccounts` (Infrastructure). Pages `People/Employees` (`employees.view` Admin+Manager; `employees.manage` Admin).
- Login → Employee/Supplier relationships are `ClientNoAction` (with `Restrict`, EF cleared `SupplierId` on loaded logins when a supplier was soft-deleted).

## Purchasing (PUR-01)
- Area `Purchasing` (Admin, Manager, InventoryOfficer). `PurchaseOrderService`: drafts get `PO-yyyy-######` inside the save transaction; edits replace draft lines wholesale; `Draft`/`Rejected` are editable (editing a rejected order returns it to draft); `SubmitAsync` re-validates (supplier and variants still active). Totals come only from `PurchaseOrderLine.LineTotal`.
- Purchase orders are `IFinancialRecord` (never deleted) and `IConcurrencyVersioned`; they never touch stock (no `StockService` dependency, tested).
- Line lists posted by script use `Lines.Index` + `Lines[key].X` (non-sequential keys bind); lines with quantity 0 are dropped.
- Decisions (PUR-02): `ApproveAsync` / `RejectAsync` (PendingApproval only), `CancelAsync` (open, nothing received), `ShortCloseAsync` (PartiallyReceived); all need the order's `Version`, reasons are required for reject/cancel/close. Self-approval is blocked only when setting `Purchasing.BlockSelfApproval` is `true` (`AppSettings`).
- Notifications: `NotificationService.QueueForRole/Supplier/User` only adds rows; save them with the change they report. The actor is never notified; role messages expand to one row per active user (`IUserDirectory`). Don't put links to pages that don't exist yet (supplier messages have none until SUP-01).
- Reading notifications: `NotificationInbox` (always the current user's rows; someone else's id behaves as missing → 404). Links are followed only if `NotificationInbox.SafeLink` accepts them (app-relative). The bell is the `NotificationBell` view component in `_AppLayout`; `/Notifications/summary` feeds its one-minute refresh.
- Supplier portal (SUP-01): `SupplierPortalService` — every query starts from `Visible()` (claim `SupplierId`, `ApprovedAt != null`); supplier-facing records (`SupplierOrderDetails`) have no notes, names or average costs. Supplier notifications link to `/Supplier/Orders/{id}`. PO `Notes` are internal (the form says so).
- Supplier answers (SUP-02): `SupplierPortalService.ConfirmAsync` / `DeclineAsync` (permission `supplierportal.orders.respond`, `Approved` only, version-checked, reason required to decline). They load through the same supplier filter (another supplier's order → `supplierportal.not_found` → 404) and set `SupplierRespondedAt/ById`. Staff are told with `NotificationService.QueueForRolesAndUsersAsync` (one row per person across roles and named users).
- Supplier account (SUP-03): `SupplierFinanceService` (permission `supplierportal.finance.view`, always `ICurrentUser.SupplierId`): balance (accepted − returned − paid), receipts with lines (agreed unit costs, refusal reasons), posted payments with receipts settled, approved/dispatched returns. No notes, staff names or average costs. Pages `Supplier/Account` (a login without a supplier sees a "No supplier linked" page, never a 404 on a nav link) and `Supplier/Account/receipts/{id}` (another supplier's → 404); "Owed to you" on the supplier dashboard.
- Portal polish (SUP-04): `SupplierOrderQuery` `From`/`To` (order date, `DateFilter.Ordered`); A4 supplier copies `Supplier/Orders/{id}/print` (through `SupplierPortalService.GetAsync`, so another supplier's → 404) and `Supplier/Account/receipts/{id}/print` (through `SupplierFinanceService.GetReceiptAsync`). Same no-notes rule as the pages.
- Isolation suite (QA-02): `SupplierIsolationTests` scans every supplier page for another supplier's records and for internal data (PO/GRN/payment notes, inspection notes, staff names, average cost), tries the other supplier's ids on every id route (POSTs with a valid token) and notifications. Supplier-facing by design: refusal reasons, a return's reason and dispatch reference. New supplier pages go into its page list.
- New icons: add the name in `tools/build-icon-sprite.py`, `npm pack lucide-static`, rebuild; check the sprite diff only adds the new symbol.

## Goods receiving (PUR-04)
- `GoodsReceiptService.PostAsync(orderId, GoodsReceiptInput)` posts on save (no drafts): GRN number, accepted → `StockService.IncreaseAsync(GoodsReceipt)` at the PO line's `UnitCost` with `AverageCost.Blend`, rejected → `Rejections` (never stock), PO lines/status, `AcceptedTotal`, manager notification, all in one transaction (rolls back on any stock failure). The form sends only accepted/rejected per PO line; everything else comes from the order.
- Receivable statuses: `PurchaseOrderStatuses.IsReceivable` (Approved, SupplierConfirmed, PartiallyReceived). Over-delivery refused; reason required for rejections; supplier invoice number unique per supplier; PO `Version` must match (concurrent receipts: only one wins, tested on SQL Server).
- `GoodsReceipt` is `IFinancialRecord` and never edited after posting; corrections come with purchase returns (RET-02) and adjustments (INV-05). Rejection reasons are seeded by `ReferenceDataSeeder` into an empty list.
- Lists and print (PUR-05): `PurchaseOrderQuery`/`GoodsReceiptQuery` take optional `From`/`To` (order date; Dhaka business day received via `IBusinessCalendar.ToUtcRange`); `DateFilter.Ordered` swaps reversed dates. A4 documents `Purchasing/Orders/{id}/print` (no internal notes; unapproved/cancelled/declined orders carry a "not an order" banner) and `Purchasing/Receipts/{id}/print`, both `_PrintLayout` + `print-a4.css`, permission `purchasing.po.view`.
- Permissions: `purchasing.receive` to post (Manager, InventoryOfficer); `purchasing.po.view` to see receipts (`/Purchasing/Receipts`).

## Sale pricing (POS-02)
- All sale money comes from `PricingCalculator.Calculate(lines, invoiceDiscount, policy)` (Application/Features/Sales): pure, no database. Callers pass prices loaded on the server (`PricingLine.UnitPrice` = current selling price), never client values. Preview and checkout must use the same call.
- Rules: 2 dp, `MidpointRounding.AwayFromZero` (`PricingCalculator.Round`); VAT-inclusive prices; invoice discount shared by line amount after line discounts; rounding differences to the largest line (first of equals); shares and line VAT always add up (randomised invariant test). `NetUnitPrice` 4 dp (refund basis).
- `RequiresDiscountOverride` compares in taka (`Round(amount × limit / 100)`), not rounded percentages. Policy from `AppSettings.GetPricingPolicyAsync` (`Sales.VatRatePercent` default 0, `Sales.MaxDiscountPercent` default 10; bad values fall back to defaults).

## Cash registers (POS-01)
- `CashRegisterService` (Application/Features/Sales): `OpenAsync` (needs `ICurrentUser.EmployeeId`; one open session per register and per employee — filtered unique indexes `UX_CashRegisterSessions_Open*`, and a racing insert's `DbUpdateException` is turned back into the friendly message), `CloseAsync` (opener, or `register.view.all` + reason = force close; version-checked; variance = counted − expected; managers notified over `Sales.RegisterVarianceThreshold`), `GetAsync` (opener or view.all, else null → 404), `ListAsync`.
- Expected cash comes only from `CashSummaryFor` / `CashSummary`; add cash payments, refunds and cash expenses there when they exist. Payment methods and two registers are seeded by `ReferenceDataSeeder` into empty tables; `TillSetupService` (SYS-03b, `settings.business`, page `Administration/Till`) manages them: never deleted, codes fixed, new methods never cash, the cash method stays on, internal methods hidden, an open register keeps its warehouse and stays on.
- Pages: `Sales/Register` (own session, `register.operate`), `Sales/Register/Sessions` (`RegisterSessionsController`, view.all; details allow the opener too). Admin is in the Sales area only for sessions.

## Payments (FIN-01)
- `PaymentService.PostAsync(PaymentRequest)` (Application/Features/Finance): validates amount (2 dp), active method, reference (required when the method says so; once per method among posted payments), one party at most, register session (only the current employee's open one), and allocations (sum = amount, each ≤ outstanding, target's party and direction must match). Numbers `PAY-yyyy-######`. Joins the caller's transaction if there is one, else opens its own.
- Documents keep a paid-amount cache plus `Version` (`GoodsReceipt.PaidAmount`): update the cache on the tracked entity so racing payments hit a concurrency conflict. No CK comparing two decimal columns (SQLite stores decimals as text). `FindReceiptMismatchesAsync` checks cache vs allocations.
- `VoidAsync` (permission `finance.payments.void` in the service, reason required, version-checked) reverses the caches; payments are never deleted. New allocation targets (sale, returns) add a column to `PaymentAllocation`, the CK, `AllocationTarget`, and the validation/caches here.

## Checkout and POS (POS-03/04)
- `CheckoutService` (Application/Features/Sales): `PreviewAsync` (display only) and `CheckoutAsync` both price with `PricingCalculator` from current `SellingPrice`. Checkout needs the cashier's open session (warehouse = register's), refuses duplicate lines/inactive items, discount override = holder of `sales.discount.override` or `IManagerApproval.VerifyAsync` (Identity, lockout on failure), tenders (only cash gives change), due → active customer within `CreditLimit` (Σ completed `DueAmount`). One transaction: `INV-` number, `Sale` + `SaleLine` (`UnitCost` = `AverageCost` snapshot), `StockService.DecreaseAsync` per line by `VariantId`, `PaymentService.PostAsync` per tender (target `Sale`). `IdempotencyKey` (unique) makes repeats return the first sale.
- `Sale.PaidAmount`/`DueAmount` are caches with `Version`, kept by `PaymentService`; `FindReceiptMismatchesAsync` also checks sales. Customers with sales/payments can't be removed.
- Concurrency is proven on SQL Server in `CheckoutDatabaseTests` (POS-07): parallel tills never oversell, refused carts leave nothing, carts in any line order don't deadlock, a repeated key makes one sale. Parallel tests give each task its own cashier with `AmbientUser.Current` (pass `new AmbientUser()` to `SqlServerServices.Build`).
- Held sales (POS-08): `HeldSaleService` (own carts only via `ICurrentUser.EmployeeId`, max 20; no prices, no stock reserved; `ResumeAsync` returns today's price and stock for the session's warehouse, drops items no longer sold and inactive customers with notices, then deletes the row). POS endpoints `hold`, `held`, `held/{id}/resume|discard`. `DiscountKind` serialises as a number (0 amount, 1 percent).
- Exchanges (RET-03): `ExchangeService` opens the transaction; `SalesReturnService.CreateAsync` and `CheckoutService.CheckoutAsync` **join a caller's transaction** when one is open (commit only when they own it). Exchange credit = internal `PaymentMethod` (`IsInternal`, code `EXCHANGE`, ensured by `ReferenceDataSeeder`): lists filter `!IsInternal`, `PaymentService` refuses it unless `PaymentRequest.AllowInternalMethod`, set only via `SalesReturnRequest.ExchangeCredit` / `CheckoutRequest.AllowExchangeCredit` from `ExchangeService`. Page `Sales/Exchanges`.
- Form rows: compute the padding target once before the loop (`var target = …; while (rows.Count < target)`); a condition that grows with the list never ends.
- POS page: `Sales/Pos` (`sales.pos`; "no register" page when none is open), JSON endpoints `products`, `scan`, `preview`, `checkout`; script `wwwroot/js/pos.js` sends no prices and the antiforgery token in the `RequestVerificationToken` header; styles in `wwwroot/css/pos.css` (loaded via `@section Styles`). Write server data with `textContent` only.

## Invoices (POS-05)
- `SaleQueryService` (list, details): every query starts from `Visible()` (`sales.view.all` = all; `sales.view.own` = `SalespersonId == EmployeeId`; otherwise none). It ignores query filters so invoices keep removed names. Pages use `[Authorize(Policy = AnyPermissionPolicies.SalesHistory)]`; add other any-of policies to `AnyPermissionPolicies` (Web/Authorization), which nav items may also name.
- Printable documents use `_PrintLayout` (no app chrome, `print.css` + `print.js`, `@section Styles` for the page size: `print-receipt.css` or `print-a4.css`). Razor always renders `data-*` attributes (even null), so auto-print is the class `gp-print-page--autoprint`. Shop details: `AppSettings.GetShopProfileAsync`.
- `Sale.ChangeGiven` stores cash handed back; receipts show cash tendered = cash payments + change.

## Sale cancellation (POS-06)
- `SaleCancellationService.PlanAsync` (what would be refunded / why not; null without `sales.cancel`) and `CancelAsync(id, version, reason)`: one transaction — sale `Cancelled` (Due 0, saved first to claim the version), `StockService.IncreaseAsync(SaleCancellation)` per line by `VariantId` with `AverageCost.Blend`, then one Outbound refund per posted inbound payment via `PaymentService.PostAsync` (target `Sale`). Same-day rule: setting `Sales.CancelSameDayOnly` (default true).
- Refunds: `PaymentService` accepts Outbound → `Sale` only for cancelled sales (outstanding = `PaidAmount`); `RefundThroughSaleRegister` lets a `sales.cancel` holder pay cash through the sale's own still-open session; `CashRegisterService.ExpectedCashInOpenSessionAsync` guards the drawer. Voiding payments of a cancelled sale is refused.

## Customer dues (FIN-02)
- `CustomerAccountService` (Application/Features/Finance): `GetAccountAsync` (open invoices oldest first, recent payments), `DuesAsync(ids)` (for lists, summed in memory), `CollectAsync` (permission `customers.dues.collect` in the service; amount ≤ due; oldest first or one `SaleId`; cash needs the collector's own open session; one `PaymentService.PostAsync`), `StatementAsync(from, to)` (built in memory: sale debit, payment credit, cancellation credit, refund debit; closing = Σ completed due), `ReceiptAsync` (only the customer's own inbound payment, else null → 404).
- Pages: `CustomerAccountsController` (`People/Customers/{customerId}/dues|statement|receipts/{paymentId}`); the money receipt uses `_PrintLayout` + `print-receipt.css`. Customer list filter `due=true`.

## Sales returns (RET-01)
- `SalesReturnService`: `FindSaleAsync` (exact invoice number, any sale), `GetReturnableAsync`, `CreateAsync` (server-priced lines; auto-completes in window and under the limit from `AppSettings.GetReturnPolicyAsync`, else `PendingApproval` + manager notification), `ApproveAsync`/`RejectAsync` (`sales.returns.approve`, never the taker, version-checked), `ListAsync`/`GetAsync` (`Visible()`: view.all or approve = all, else own), `ForSaleAsync`.
- Completion is one transaction: `SaleLine.QuantityReturned`, `StockService.IncreaseAsync(SalesReturn)` by `VariantId` with `AverageCost.Blend`, `Rejections` for damaged, due first (`Sale.DueReducedByReturns`, so Due = Grand − Paid − DueReducedByReturns), then `PaymentService.PostAsync` Outbound → `AllocationTarget.SalesReturn` (`SalesReturn.RefundPaid` cache). Pending returns reserve their quantities; claiming the sale's version stops two returns taking the same items.

## Supplier payables (FIN-03)
- `SupplierAccountService` (Application/Features/Finance): reads need `finance.balances.view` (else null/empty: inventory officers see suppliers, not money); `PayAsync` needs `finance.supplierpayments.create` (Manager), amount ≤ owed, oldest receipts first or one `GoodsReceiptId`, cash through the payer's own open session if any (drawer guarded) else no session; `StatementAsync` (receipts owed, payments paid, voided payments excluded), `VoucherAsync` (own supplier only). Receipt outstanding is computed in memory (no SQL comparison of two decimal columns on SQLite).
- Pages: `SupplierAccountsController` (`People/Suppliers/{supplierId}/pay|statement|vouchers/{paymentId}`; A4 voucher via `_PrintLayout` + `print-a4.css`), supplier list `owed=true` + "We owe" column, receipt page paid status and "Pay this receipt". Long statement descriptions use `.gp-cell-wrap`.

## Rejections register (INV-04)
- `RejectionService` (Application/Features/Inventory): `ListAsync` (pending = resolved < quantity; source number and supplier looked up per source type), `GetAsync`, `ScrapAsync` (`inventory.rejections.manage`) and `RestockAsync` (`inventory.rejections.restock`, `StockService.IncreaseAsync(RejectionRestock, StockSourceType.Rejection)` at the current average cost). Both need notes, the rejection's `Version`, and a quantity ≤ outstanding; each adds a `RejectionResolution`. RET-02 adds the ReturnToSupplier resolution through purchase returns.
- Pages: `Inventory/Rejections` (any-of policy `AnyPermissionPolicies.Rejections`); one form with two `formaction` buttons, each carrying its own `data-gp-confirm`.

## Purchase returns (RET-02)
- `PurchaseReturnService` (Application/Features/Purchasing): `GetReturnableAsync` (per GRN line: accepted − returned in non-rejected returns; per linked `Rejection` (`SourceLineId` = GRN line): waiting − pending returns), `CreateAsync` (`purchasing.returns.create`, reason required, `PR-` number in the transaction, claims the receipt's `Version`, managers notified, always `PendingApproval`), `ApproveAsync`/`RejectAsync` (`purchasing.returns.approve`, version-checked, self-approval only blocked by `Purchasing.BlockSelfApproval`), `DispatchAsync` (Approved → Dispatched, reference required).
- Approval is one transaction: rejection lines get a `ReturnToSupplier` `RejectionResolution`; stock lines `StockService.DecreaseAsync(PurchaseReturn)` by `VariantId` at the GRN line cost (roll back on `stock.insufficient`); `GoodsReceipt.ReturnedAmount += CreditAmount`.
- Payables are always `AcceptedTotal − ReturnedAmount − PaidAmount` (PaymentService, SupplierService, SupplierAccountService, GoodsReceiptService). A receipt can go negative (supplier credit): `SupplierAccount.Credit` lowers `TotalPayable` and `PayAsync`'s limit. Supplier cash refunds (inbound allocations to a purchase return) are not built yet.
- Pages: `Purchasing/Returns` (list, `new/{receiptId}`, details with approve/reject/dispatch); "Return to supplier" on the receipt page; the rejection page links to it.

## Expenses (FIN-04)
- Area `Finance` (Admin, Manager). `ExpenseService` (Application/Features/Finance): `CreateAsync`/`VoidAsync`/categories need `finance.expenses.manage` (Manager); `ListAsync`/`GetAsync` also allow `finance.balances.view` (any-of policy `AnyPermissionPolicies.Expenses`). `EXP-` number in the transaction; `FromDrawer` = cash from the recorder's own open session, capped by `ExpectedCashInOpenSessionAsync`.
- `CashSummary.Expenses`: posted drawer expenses, plus ones voided after the session closed (closed sessions keep their counted figures). Expenses are `IFinancialRecord`: void, never edit or delete. `ExpenseCategories` are seeded into an empty table and only switched off.

## Reports (RPT-02)
- Area `Reports` (Admin, Manager for now; later reports add their roles to `AreaAuthorizationConvention`). Report services live in `Application/Features/Reports`, are read-only, check their `reports.*` permission in the service, and sum money in memory.
- Date ranges: `IBusinessCalendar.Resolve(DateRangePreset, from, to)` and `ToUtcRange` (Dhaka business days); validate custom ranges (`ProfitAndLossService.MaxDays` = 366) before resolving. Labels: `ReportLabels` (Web/Areas/Reports).
- `ProfitAndLossService`: definitions in BUSINESS_WORKFLOWS §9 (excl. VAT; returns on their completion day with cost reversed; stock losses = adjustments without held damaged lines + scrapped non-GRN rejections; posted expenses). Query translation is checked on SQL Server in `ReportDatabaseTests`. Razor HTML-encodes `৳`: decode pages in tests before matching amounts.

## Dashboards (DSH-01/02)
- Date filter: partial `_DateRangeFilter` with `DateRangeFilter(preset, range, idPrefix)` (Web/Formatting); GET `preset`/`from`/`to`; services resolve with `SalesSummaryService.ResolveRange` (custom ≤ 366 days).
- Sales figures come from `SalesData.LoadAsync` (internal, Features/Reports): completed sales on their date, completed returns on their completion day, excl. VAT, recorded costs. `ProfitAndLossService` and `SalesSummaryService` both use it, so every page agrees. `SalesSummaryService.GetAsync` needs `reports.sales` (all) or `reports.sales.own` (own sales); `GetManagerOverviewAsync` needs `dashboards.manager`.
- Sales report (RPT-01): `Reports/Sales` (any-of `AnyPermissionPolicies.SalesReports`; Reports area admits all staff roles, each report checks its own permission). Profit columns only with `reports.profit`. `SalesDay` carries units, gross sales, returns, VAT and cost per day; months are grouped in the view model.
- Role dashboards (DSH-04/05): sales staff see own figures from `SalesSummaryService` (own scope), their open register and latest invoices (`SaleQueryService` own scope); inventory officers see `DashboardService.GetInventoryOverviewAsync` (receivable POs soonest first with "Late", rejections waiting, adjustments waiting, transfers today) plus the stock summary.
- Purchasing report (RPT-03): `PurchasingReportService` (`reports.purchasing`; Admin, Manager, InventoryOfficer): orders by order date (placed = past approval; cancelled counted apart), receipts by `ReceivedOn` (accepted, refused units and reasons, late = after the order's expected date), approved returns by approval day; paid in range and owed now only with `finance.balances.view`. Page `Reports/Purchasing` (`supplierId` narrows to one supplier).
- Inventory report (RPT-04): `InventoryReportService` (`reports.inventory`): positive balances now at `AverageCost` and `SellingPrice` by warehouse and category (removed products included while they hold stock), ledger movements in the range by type, items not sold in the range (no completed `SaleLine` dated in it; cancelled sales don't count), rejections waiting. Page `Reports/Inventory`; low stock and movement detail stay on the Inventory pages.
- Employee sales (RPT-05): `EmployeeSalesReportService` (`reports.employees`, Admin+Manager): per salesperson from `SalesData` (sales on their date, returns on completion day against the original salesperson), discounts (line + invoice, as given), override sales, cancellations by cancellation day, closed-session cash variance; profit only with `reports.profit`. Page `Reports/Employees`.
- Exports and printing (RPT-06): `ISpreadsheetWriter` (Application/Common/Exports; Infrastructure `ClosedXmlSpreadsheetWriter`: typed cells, header filter, frozen panes, quote prefix on formula-like text) + `ReportSpreadsheets` (Web/Areas/Reports/Exports) built from the same report object as the page, so hidden columns stay hidden. Each report has `GET …/export` with its own policy **and** `reports.export`; a bad range redirects to the page. Buttons: partial `_ReportActions` (Print via `data-gp-print` in app.js; Excel only with `reports.export`). Print styles at the end of app.css hide chrome, filters and buttons.
- Admin dashboard (DSH-03): `IAdminDashboardQueries` (Infrastructure: accounts, failed sign-ins in 24 h, temporary passwords, sign-in activity) + today's `SalesSummaryService` + latest `AuditLogService` rows; links only to pages that exist.
- Charts: `<canvas data-gp-chart="json">` + `wwwroot/js/charts.js` (colours from tokens.css) + `wwwroot/lib/chartjs/chart.umd.min.js`, loaded in `@section Scripts`. Build the JSON on the server (`DashboardCharts`).

## Responsive and print (QA-05)
- Wide tables sit in `.table-responsive` (it is `position: relative`, so hidden header labels can't widen the page). Long unbroken values in `.gp-details` wrap. Check layouts with `tools/responsive-sweep.py` (every menu page × role × 375/768/1280 px: overflow and console errors) after UI changes.
- Back-office pages print on A4 (`@page` in app.css); in print, tables don't scroll and tighten to fit, and `.gp-tabs`, filters and anything marked `.gp-no-print` are hidden. Print documents (`_PrintLayout`) don't load app.css: their size comes from `print-receipt.css`/`print-a4.css`. SKUs in print tables use `.gp-invoice__code` (no wrap); with many number columns put the SKU under the item name.

## Audit log viewer (SYS-01)
- Area `Administration` (Admin, Manager): `Administration/Audit` (list with record type, record id, action, user and Dhaka-day filters; details with before/after values, IP and request ID), any-of policy `AnyPermissionPolicies.Audit`. Don't name an area `System`: it would shadow the `System` namespace in Web code.
- `AuditLogService` (Application/Features/Administration) is read-only. `audit.view.all` sees everything; `audit.view.business` sees only `AuditLogService.BusinessEntityNames`, an allowlist built from the Domain Catalog/Inventory/Purchasing/Sales/Finance namespaces plus `Customer` and `Supplier`. New administrative types stay hidden by default. Entries the user may not see behave as missing (404).

## Settings and health check (SYS-03)
- `SettingsService` (`settings.business`, Admin+Manager): reads through `AppSettings` (defaults filled in) and upserts the Settings rows invariant-culture; percentages 0–100 with ≤2 dp, taka with ≤2 dp; empty optional shop details are stored as "" (read as not set). New business settings: add the key to `AppSettings`, `BusinessSettings` and the page.
- `HealthCheckService` (`system.health`, Admin): `StockService.FindMismatchesAsync` + `PaymentService.FindReceiptMismatchesAsync`, labelled with SKU/warehouse and document numbers. Read-only. Pages `Administration/Settings`, `Administration/Health`.

## Naming
PascalCase types/methods, `_camelCase` private fields, `Async` suffix, `*Service`, `*ViewModel`, `*Dto`, enum statuses stored as strings. Document numbers: `INV-`, `PO-`, `GRN-`, `SR-`, `PR-`, `PAY-`, `EXP-`, `ADJ-` + `yyyy-` + 6 digits.

## Workflow
Branch `claude/<feature>` from latest `develop` → commit (conventional commits) → `dotnet build` + `dotnet test` → PR to `develop`. Never push to `main`/`develop`, never force-push, never merge. Update `DEVELOPMENT_PROGRESS.md`, `TASK_BACKLOG.md`, `DAILY_DEVELOPMENT_LOG.md`, `GITHUB_DELIVERY_LOG.md` with each task.

## Local commands
```bash
docker run -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='<dev password>' -p 1433:1433 -d mcr.microsoft.com/mssql/server:2022-latest
dotnet user-secrets set "ConnectionStrings:Default" "<connection string>" --project src/GarmentsPOS.Web
dotnet tool restore   # pinned dotnet-ef
dotnet ef database update --project src/GarmentsPOS.Infrastructure --startup-project src/GarmentsPOS.Web
dotnet build GarmentsPOS.slnx
dotnet test --solution GarmentsPOS.slnx   # xUnit v3 on Microsoft Testing Platform (see global.json)
dotnet run --project src/GarmentsPOS.Web
```
