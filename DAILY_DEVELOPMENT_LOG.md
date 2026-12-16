# GarmentsPOS — Daily Development Log

## 2026-12-11 (Asia/Dhaka)
- **Task:** PLN-01 — planning stage
- **Branch:** `claude/planning-docs` · PR [#1](https://github.com/trrahad007/GarmentsPOS/pull/1)
- **Work:** Inspected repository (empty apart from README; `main` and `develop` at `2589cd9`; no PRs or CI). Wrote architecture, database design, business workflows, role permissions and roadmap documents; created `CLAUDE.md` and tracking files.
- **Build / tests:** Not applicable (documentation only; no code yet).
- **Blockers:** Owner approval; local .NET SDK unverified; dev SQL Server not set up.
- **Next:** After approval, FND-01 (solution skeleton) and FND-02 (CI).
- **11:54 update:** Owner approved all planning documents and accepted every recommended default (VAT configurable/0%, 10% discount limit, credit for registered customers, 7-day return window, self-approval allowed but audited, multi-warehouse schema, moving weighted-average cost). Started FND-01; blocked because `api.nuget.org` is not on the cloud session's network allowlist.
- **12:05 update:** NuGet access enabled by owner. Completed **FND-01** (solution skeleton: 6 projects, central package versions pinned to .NET 10 LTS, warnings as errors, xUnit v3 on Microsoft Testing Platform, minimal MVC host with `/health`) and **FND-02** (GitHub Actions CI).
  - **Branch:** `claude/foundation` (stacked on `claude/planning-docs`) · commit `e34eea7` · PR [#2](https://github.com/trrahad007/GarmentsPOS/pull/2)
  - **Build:** Release, 0 warnings, 0 errors (clean copy). **Tests:** 10 passed, 0 failed.
  - **Remaining:** FND-03 (DbContext, conventions, interceptors, clock) next.
- **12:10 update:** Owner asked to merge PR #1 and PR #2; both merged into `develop` (`f02550e`, `3a6d816`) and the owner's local repo fast-forwarded to `develop`.
- **12:23 update:** Completed **FND-03** database foundation (base entities, `AppDbContext` conventions, soft-delete filter, audit interceptor with same-transaction audit rows and financial-delete guard, `IClock`, `IBusinessCalendar`, initial migration).
  - **Branch:** `claude/database-foundation` · commit `c9df60b` · PR [#3](https://github.com/trrahad007/GarmentsPOS/pull/3)
  - **Build:** 0 warnings, 0 errors. **Tests:** cloud workspace 38 passed / 1 skipped (SQL Server, Docker images blocked); **GitHub CI 39/39 passed including SQL Server 2022**.
  - **Remaining:** FND-04 Identity next.
- **12:37 update:** Attempt to merge PR #3 was blocked by an automated safety check; merges left to the owner and branches stacked. Completed **FND-04** Identity (ApplicationUser/Role, Employee & Supplier entities, password/lockout policy, inactive-user sign-in block and session invalidation, secure cookie, role seeding, audit redaction and value-based change detection).
  - **Branch:** `claude/identity` (stacked on #3) · commit `f4ad7cf` · PR [#4](https://github.com/trrahad007/GarmentsPOS/pull/4)
  - **Build:** 0 warnings. **Tests:** local 57 passed / 3 skipped (SQL Server); **CI 60/60 passed**.
  - **Remaining:** FND-05 permissions next.
- **12:43 update:** Completed **FND-05** permissions (65 permission codes, role matrix, claims factory, one policy per permission, deny-by-default fallback, area guards, controller authorization convention test).
  - **Branch:** `claude/permissions` (stacked on #4) · commit `14fe89c` · PR [#5](https://github.com/trrahad007/GarmentsPOS/pull/5)
  - **Build:** 0 warnings. **Tests:** local 167 passed / 3 skipped; **CI 170/170 passed**.
  - **Remaining:** FND-06 sign-in pages next.
- **12:55 update:** Completed **FND-06** sign-in pages (login by username/email, lockout and deactivation messages, forced password change, activity log, per-IP rate limit, global antiforgery) plus design tokens, self-hosted Inter and the sign-in layout; visually checked at desktop and phone sizes.
  - **Branch:** `claude/sign-in` (stacked on #5) · commit `d89af13` · PR [#6](https://github.com/trrahad007/GarmentsPOS/pull/6)
  - **Build:** 0 warnings. **Tests:** local 199 passed / 3 skipped; **CI 202/202 passed**.
  - **Remaining:** FND-07 error handling next.
- **13:05 update:** Completed **FND-07** (correlation IDs, central exception handling with problem JSON and friendly pages, 409 on conflicts, strict CSP and security headers, paging) — PR [#7](https://github.com/trrahad007/GarmentsPOS/pull/7), commit `fb7bc9e`, CI 228/228. Completed **FND-08** (concurrency-safe document numbering, Development-only demo accounts for every role) — PR [#8](https://github.com/trrahad007/GarmentsPOS/pull/8), commit `b36bc93`, CI 248/248 incl. 25 parallel numbers on SQL Server. Foundation phase complete pending owner merges.
  - **Remaining:** UI foundation (application shell, dashboards) next.
- **13:18 update:** Completed the **application shell** (UI-01 finished, UI-02, UI-05, UI-06): self-hosted Bootstrap mapped to tokens, Lucide sprite, permission-filtered collapsible sidebar, top bar, toasts, five role dashboards with real data only; visually checked in Chrome (desktop, collapsed, menu, phone).
  - **Branch:** `claude/app-shell` (stacked on #8) · commit `b5bb0fd` · PR [#9](https://github.com/trrahad007/GarmentsPOS/pull/9)
  - **Build:** 0 warnings. **Tests:** local 275 passed / 6 skipped; **CI 281/281 passed**.
  - **Open PRs awaiting owner merge (in order):** #3, #4, #5, #6, #7, #8, #9.
  - **Next task:** CAT-01 catalog lookups (item groups, categories, brands, sizes, colours) with the first list page, which also completes UI-04 (filter bar, pagination, confirm modal).
- **14:10 update:** On owner request merged PRs #3–#9 into `develop` (`613a5d3` … `7ad62f7`) and fast-forwarded the owner's local repo. Started the app on the owner's Mac: added `tools/start-dev.sh` + `Start GarmentsPOS.command` (dedicated SQL container on the next free port, secrets in User Secrets); app migrated and seeded a real SQL Server 2022 and the Admin dashboard showed 5 employees, 7 accounts, 2 suppliers. Fixed issues found while running it (blank 400 on expired form tokens, SQL log noise, HTTPS warning) — PR #10.

## 2026-12-12 (Asia/Dhaka)
- **13:40:** Owner approved; merged PR #10 (`698f694`) and updated the owner's local repo.
- **13:49:** Completed **CAT-01** catalog setup (item groups, categories, brands, sizes, colours; starter reference data; list/search/paging/forms/confirm dialog, completing UI-04). Found and fixed while testing: URL slug bound into the form model (blocked saving colours and item groups), EF severing children of a soft-deleted group, a SQL-Server-only check constraint, narrow-screen table wrapping.
  - **Branch:** `claude/catalog-lookups` · PR [#11](https://github.com/trrahad007/GarmentsPOS/pull/11)
  - **Build:** 0 warnings. **Tests:** local 326 passed / 6 skipped; **CI 332/332 passed** (run started manually: GitHub did not trigger the pull_request run).
  - **Next task:** CAT-02/CAT-03 products and the size × colour variant generator (SKU, barcode, prices).
- **14:05:** Owner approved; merged PR #11 (`af7b800`).
- **19:15:** Completed **CAT-02/CAT-03** products and the size × colour variant generator (SKU generation, in-store EAN-13 barcodes, per-variant price and reorder level, server-side price permission, optimistic concurrency on variants, lookup removal blocked while in use). Work ran past the 9–5 window at the owner's request.
  - **Branch:** `claude/products-variants` · commit `858b25a` · PR [#12](https://github.com/trrahad007/GarmentsPOS/pull/12)
  - **Build:** 0 warnings. **Tests:** local 404 passed / 6 skipped; **CI 410/410 passed** including SQL Server.
  - **Limitations:** product/variant removal doesn't yet check stock or sales (added with INV-01/POS).
  - **Next task:** INV-01 stock ledger (`StockService`, `StockBalances`, `StockTransactions`), or CAT-05 demo catalog.

## 2026-12-13 (Asia/Dhaka)
- **12:22:** Owner approved; merged PR #12 (`7fa2941`).
- **12:30:** Completed **INV-01** stock ledger: warehouses (MAIN/BACK seeded), `StockBalances`, append-only `StockTransactions`, `StockService` (atomic conditional decrease, race-safe increase, transaction required, reconciliation), architecture test guarding stock writes, removal blocked for products/variants with stock history.
  - **Branch:** `claude/stock-ledger` · commit `8f3b3f5` · PR [#13](https://github.com/trrahad007/GarmentsPOS/pull/13)
  - **Build:** 0 warnings. **Tests:** local 424 passed / 8 skipped (SQL Server); **CI 432/432 passed**, including 20 parallel sales against 5 units on SQL Server (exactly 5 sold).
  - **Limitations:** no stock screens yet.
  - **Next task:** INV-02 opening balances + demo stock, then INV-03 stock views.
- **12:32:** Owner approved; merged PR #13 (`bab5f45`).
- **12:45:** Completed **INV-02** opening stock (service, `inventory.opening` permission, Inventory → Opening stock pages) and **CAT-05** demo catalog (16 products, 155 variants, opening stock in both warehouses through the ledger). Fixed while checking pages: row-action cells broke table borders, EF query-filter warnings on stock navigations, validation summary inline style blocked by CSP.
  - **Branch:** `claude/opening-stock` · commit `f81359f` · PR [#14](https://github.com/trrahad007/GarmentsPOS/pull/14)
  - **Build:** 0 warnings. **Tests:** local 451 passed / 8 skipped; **CI 459/459 passed**.
  - **Next task:** INV-03 stock views (by product, size/colour, warehouse; movement history; low stock).
- **12:49:** Owner approved; merged PR #14 (`96c935c`).
- **13:00:** Completed **INV-03** stock views: Stock (by product, alerts, value), product size × colour grid per warehouse, variants by warehouse, Stock movements (filters, who), Low stock; live stock figures on the Inventory and Manager dashboards. Fixed: sidebar highlighted every item sharing a controller; row-header table cells lacked padding/borders.
  - **Branch:** `claude/stock-views` · commit `963fc86` · PR [#15](https://github.com/trrahad007/GarmentsPOS/pull/15)
  - **Build:** 0 warnings. **Tests:** local 477 passed / 9 skipped; **CI 486/486 passed**.
  - **Next task:** PPL-01 supplier management (prerequisite for purchasing), or INV-05 stock adjustments.
- **14:19:** Owner approved; merged PR #15 (`ec234f1`).
- **14:30:** Completed **PPL-01** supplier management (People → Suppliers: list, details with portal logins, add/edit with SUP-#### codes, activate/deactivate, remove when unused). Portal logins now follow their supplier: deactivating it blocks sign-in and ends sessions within 5 minutes. Fixed: login → supplier/employee links used `Restrict`, which made EF clear `SupplierId` on loaded logins when a supplier was soft-deleted.
  - **Branch:** `claude/suppliers` · commit `146a215` · PR [#16](https://github.com/trrahad007/GarmentsPOS/pull/16)
  - **Build:** 0 warnings. **Tests:** local 522 passed / 9 skipped; **CI 531/531 passed**.
  - **Next task:** PUR-01 purchase orders (create/edit/submit).

## 2026-12-15 (Asia/Dhaka)
- **11:14:** Owner approved; merged PR #16 (`e119897`). Checked: no other changes on develop during the pause.
- **11:30:** Completed **PUR-01** purchase orders: drafts with PO numbers, edit (add a product's sizes/colours at once), submit for approval with re-validation, server-computed totals, version token, never deleted, no stock effect; Manager dashboard lists orders awaiting approval; suppliers/variants on orders can't be removed.
  - **Branch:** `claude/purchase-orders` · commit `0edc0e6` · PR [#17](https://github.com/trrahad007/GarmentsPOS/pull/17)
  - **Build:** 0 warnings. **Tests:** local 561 passed / 10 skipped; **CI 571/571 passed**.
  - **Next task:** PUR-02 approve/reject, cancel, short-close.
- **11:49:** Owner approved; merged PR #17 (`59fe33e`).
- **12:00:** Completed **PUR-02**: approve (note, active supplier, optional self-approval block), reject (reason, back to creator), cancel (open, nothing received), close short (partly received), all version-checked with a decision history; notifications stored per recipient in the same transaction (submitted → managers, approved/rejected → creator, approved/cancelled/closed → supplier logins). Bell/list deferred to SYS-02.
  - **Branch:** `claude/po-approval` · commit `de83d73` · PR [#18](https://github.com/trrahad007/GarmentsPOS/pull/18)
  - **Build:** 0 warnings. **Tests:** local 588 passed / 10 skipped; **CI 598/598 passed**.
  - **Next task:** SYS-02 notification bell and list (so the stored notifications become visible), then SUP-01 supplier portal orders.
- **12:01:** Owner approved; merged PR #18 (`1b0c98d`).
- **12:15:** Completed **SYS-02** notifications: top-bar bell (unread count, latest messages, one-minute refresh), Notifications page (All/Unread, mark read, mark all read), open → mark read + safe app-relative redirect; per-user isolation (others' ids 404); admins notified once on account lockout.
  - **Branch:** `claude/notifications` · commit `ceb09f4` · PR [#19](https://github.com/trrahad007/GarmentsPOS/pull/19)
  - **Build:** 0 warnings. **Tests:** local 620 passed / 10 skipped; **CI 630/630 passed**.
  - **Next task:** SUP-01 supplier portal: dashboard and own purchase orders.
- **15:21:** Owner approved; merged PR #19 (`69a8a91`).
- **15:35:** Completed **SUP-01** supplier portal: dashboard figures (awaiting confirmation, open orders, units to deliver, open value) and recent orders; Purchase orders list/detail limited to the signed-in supplier's approved orders (drafts, pending, rejected and other suppliers' orders are 404); supplier-facing records carry no internal notes, staff names or costs; supplier notifications open the portal page; PO notes labelled internal.
  - **Branch:** `claude/supplier-portal` · commit `773e2ef` · PR [#20](https://github.com/trrahad007/GarmentsPOS/pull/20)
  - **Build:** 0 warnings. **Tests:** local 644 passed / 10 skipped; **CI 654/654 passed**.
  - **Next task:** SUP-02 supplier confirm/decline of approved orders (shipments after PUR-03), or PUR-04 goods receiving.
- **17:30:** Owner approved; merged PR #20 (`e156778`). Outside the 9–5 window, so SUP-02 was left for the next day.

## 2026-12-16 (Asia/Dhaka)
- **12:00:** Started SUP-02. Checked: develop at `e156778`, CI green, no open PRs.
- **12:15:** Completed **SUP-02** (part 1): suppliers confirm or decline (with reason) approved orders in the portal; same supplier filter as the read side (others' orders 404), Approved only, version-checked, separate `supplierportal.orders.respond` permission; responder and time stored (migration `SupplierOrderResponse`); creator, managers and inventory officers notified once each; staff order history and banners show the answer. Shipments split out as SUP-02b (needs PUR-03).
  - **Branch:** `claude/supplier-response` · commit `360e133` · PR [#21](https://github.com/trrahad007/GarmentsPOS/pull/21)
  - **Build:** 0 warnings. **Tests:** local 662 passed / 10 skipped; **CI 672/672 passed**.
  - **Next task:** PUR-04 goods receiving with inspection (accepted goods increase stock, rejected goods recorded separately).
- **12:49:** Owner approved; merged PR #21 (`2451ca5`). Started PUR-04 on `claude/goods-receiving`.
- **13:07:** Completed **PUR-04** goods receiving: receive form per PO (accepted/rejected + reason + notes, supplier invoice), posting in one transaction (GRN number, stock in via `StockService` at PO cost, weighted average cost, `Rejections` for rejected goods, PO line totals and status, amount owed, manager notification on rejections, full rollback on failure); receipts list/details and order-page panel. Approved orders are receivable too (documented). Evidence photos split out as PUR-04b.
  - **Branch:** `claude/goods-receiving` · commit `8854f9f` · PR [#22](https://github.com/trrahad007/GarmentsPOS/pull/22)
  - **Build:** 0 warnings. **Tests:** local 690 passed / 11 skipped; **CI 701/701 passed** (incl. SQL Server parallel-receipt race test).
  - **Next task:** INV-04 rejections register and dispositions, or INV-05 stock adjustments.
