# GarmentsPOS — Task Backlog

Status values: `Todo` · `InProgress` · `InReview` (PR open) · `Done` (merged by owner) · `Blocked`
Priority: **M** = Must for 2027-01-04 · **S** = Stretch
Schedule and rationale: [docs/DEVELOPMENT_ROADMAP.md](docs/DEVELOPMENT_ROADMAP.md)

## Planning
| ID | Task | Pri | Depends on | Status |
|---|---|---|---|---|
| PLN-01 | Architecture, database, workflows, permissions, roadmap documents | M | — | Done (PR #1) |

## Foundation
| ID | Task | Pri | Depends on | Status |
|---|---|---|---|---|
| FND-01 | Solution: Domain, Application, Infrastructure, Web, UnitTests, IntegrationTests; `Directory.Build.props` (nullable, warnings) ; `.gitignore`, `.editorconfig` | M | PLN-01 | Done (PR #2) |
| FND-02 | GitHub Actions CI: restore, build, unit + integration tests (SQL Server service) on PRs to `develop` | M | FND-01 | Done (PR #2) |
| FND-03 | `AppDbContext`, base entities, conventions (decimal precision, UTC, enum strings), soft-delete filter, audit + delete-guard interceptor, `IClock`, `IBusinessCalendar` | M | FND-01 | Done (PR #3) |
| FND-04 | Identity: `ApplicationUser` (EmployeeId/SupplierId), roles, cookie config, lockout, security-stamp revalidation | M | FND-03 | Done (PR #4) |
| FND-05 | Permissions constants, role→permission map, policy provider, claims factory, area guards | M | FND-04 | Done (PR #5) |
| FND-06 | Login, logout, access denied, change password, forced first-login change, `UserActivityLogs` | M | FND-05 | Done (PR #6) |
| FND-07 | Exception middleware, correlation ID, ProblemDetails for AJAX, security headers, `Result<T>`, `PagedResult<T>` | M | FND-01 | Done (PR #7; `Result<T>` in PR #6) |
| FND-08 | Idempotent seeders (roles, dev users, lookups), `DocumentSequences` + generator, Docker SQL Server instructions | M | FND-04 | Done (PR #8; lookup seeders follow with their modules) |

## UI foundation
| ID | Task | Pri | Depends on | Status |
|---|---|---|---|---|
| UI-01 | Design tokens (official palette, Inter), Bootstrap overrides, base components CSS | M | FND-01 | Done (PR #6, PR #9) |
| UI-02 | `_AppLayout`: collapsible sidebar (permission-filtered menu), top bar (breadcrumb, search, notifications, date, role, profile) | M | UI-01, FND-05 | Done (PR #9; global search with CAT, notification bell: PR #19) |
| UI-03 | `_AuthLayout` and `_PosLayout` | M | UI-01 | InReview (`_AuthLayout` PR #6; full-screen `_PosLayout` with UI-07, PR #64) |
| UI-04 | Partials: page header, stat card, filter bar, data table, pagination, status badge, empty/loading/error states, confirm modal | M | UI-01 | InReview (PR #9 + search bar, pager, tabs, forms, confirm dialog in PR #11) |
| UI-05 | Toast notification system (TempData + JS) | M | UI-01 | Done (PR #9) |
| UI-06 | Five role dashboards as shells with empty states | M | UI-02 | Done (PR #9) |
| UI-07 | POS redesign (full-screen till, size/colour picker, payment dialog with quick cash and split, held drawer, animations, shortcuts) + Indigo accent and app-wide dark mode | M | POS-03, CAT-04 | InReview (PR #64) |
| UI-08 | Visual direction pass (unslop): warm graphite palette, dyed-indigo accent, mono codes, quiet badges/pills, folded-cloth till tiles, kraft swing tag, lead dashboard chart | M | UI-07 | InReview (PR #65) |

## Catalog and parties
| ID | Task | Pri | Depends on | Status |
|---|---|---|---|---|
| CAT-01 | Lookups: item groups, categories, brands, sizes (groups, sort), colours | M | UI-04 | Done (PR #11) |
| CAT-02 | Products CRUD (soft delete, activate/deactivate) | M | CAT-01 | Done (PR #12) |
| CAT-03 | Variant matrix generator (size × colour), SKU generation, barcode, price, reorder level; uniqueness validation | M | CAT-02 | Done (PR #12) |
| CAT-04 | Product images upload | M | CAT-02 | Done (PR #63) |
| CAT-05 | Demo catalog seed (~25 products / ~200 variants) | M | CAT-03 | Done (PR #14; 16 products / 155 variants) |
| PPL-01 | Supplier management | M | UI-04 | Done (PR #16) |
| PPL-02 | Customer management (credit limit, phone uniqueness) | M | UI-04 | Done (PR #25) |
| PPL-03 | Employee management | M | UI-04 | Done (PR #49) |
| PPL-04 | User management (create, roles, link employee/supplier, activate, reset password) | M | FND-06, PPL-01, PPL-03 | Done (PR #50) |

## Purchasing, inventory, supplier portal
| ID | Task | Pri | Depends on | Status |
|---|---|---|---|---|
| INV-01 | Warehouses; `StockBalances`, `StockTransactions`; `StockService` with atomic decrease/increase | M | CAT-03 | Done (PR #13) |
| INV-02 | Opening balance posting + demo stock seed through `StockService` | M | INV-01 | Done (PR #14) |
| INV-03 | Stock views: by product, by size/colour, by warehouse; movement history; low-stock list | M | INV-01 | Done (PR #15) |
| INV-04 | Rejections register and dispositions | M | PUR-04 | Done (PR #33) |
| INV-05 | Stock adjustments with approval | M | INV-01 | Done (PR #37) |
| INV-06 | Stock transfers | S | INV-01 | Done (PR #38) |
| PUR-01 | Purchase order create/edit/submit | M | PPL-01, CAT-03 | Done (PR #17) |
| PUR-02 | PO approval/rejection, cancel, short-close; notifications | M | PUR-01 | Done (PR #18) |
| PUR-03 | Supplier shipments model | M | PUR-02 | Todo |
| PUR-04 | Goods receipt with inspection (accepted/rejected/reasons), posting, average cost; receipt list/details | M | PUR-02, INV-01 | Done (PR #22) |
| PUR-04b | Evidence photo upload on receipt lines and rejections | S | PUR-04 | Todo |
| PUR-05 | Purchase order and receipt lists/details for Manager and Inventory Officer (lists and details exist since PUR-01/PUR-04; remaining: filters by date/status, print) | M | PUR-04 | Done (PR #46) |
| SUP-01 | Supplier portal dashboard + PO list/detail (own only) | M | PUR-02 | Done (PR #20) |
| SUP-02 | Supplier confirm/decline PO (with reason, notifications) | S | SUP-01 | Done (PR #21) |
| SUP-02b | Supplier shipment submission/updates | M | SUP-02, PUR-03 | Todo |
| SUP-03 | Supplier receipts, returns, payments and balance views | M | FIN-03 | Done (PR #45) |
| SUP-04 | Supplier portal polish (invoice print, filters) | S | SUP-03 | Done (PR #47) |

## POS and finance
| ID | Task | Pri | Depends on | Status |
|---|---|---|---|---|
| POS-01 | Payment methods; cash registers; open/close session with expected vs counted cash | M | FND-08 | Done (PR #24) |
| POS-02 | `PricingCalculator` (line/invoice discounts, proration, VAT, rounding) + unit tests | M | CAT-03 | Done (PR #23) |
| POS-03 | POS screen: search, barcode, category filter, variant picker, cart, customer, tenders, shortcuts | M | UI-03, POS-01 | Done (PR #27) |
| POS-04 | Checkout transaction (stock, payments, invoice number, idempotency, credit rules, discount override) | M | POS-02, INV-01, FIN-01 | Done (PR #27) |
| POS-05 | Invoice print (80 mm + A4) and invoice history (own / all) | M | POS-04 | Done (PR #28) |
| POS-06 | Sale cancellation with full reversal | M | POS-04 | Done (PR #29) |
| POS-07 | Concurrent checkout integration test (no oversell) | M | POS-04 | Done (PR #36) |
| POS-08 | Held/parked sales | S | POS-04 | Done (PR #43) |
| FIN-01 | `Payments` + `PaymentAllocations` service | M | FND-03 | Done (PR #26) |
| FIN-02 | Customer due collection + customer statement | M | POS-04 | Done (PR #30) |
| FIN-03 | Supplier payments + payables | M | PUR-04, FIN-01 | Done (PR #32) |
| FIN-04 | Expenses (categories, void) | M | FIN-01 | Done (PR #35) |

## Returns
| ID | Task | Pri | Depends on | Status |
|---|---|---|---|---|
| RET-01 | Sales returns (returnable qty, condition, refund calc, approval, slip) | M | POS-04 | Done (PR #31) |
| RET-02 | Purchase returns (in-stock and rejected cases, approval, supplier credit) | M | PUR-04, INV-04 | Done (PR #34) |
| RET-03 | Exchange screen | S | RET-01 | Done (PR #44) |

## Dashboards, reports, system
| ID | Task | Pri | Depends on | Status |
|---|---|---|---|---|
| DSH-01 | Date-range filter component (Dhaka business days) | M | UI-04 | Done (PR #40) |
| DSH-02 | Manager dashboard (real data + Chart.js) | M | POS-04, PUR-04 | Done (PR #40) |
| DSH-03 | Admin dashboard | M | DSH-02 | Done (PR #53) |
| DSH-04 | Sales employee dashboard | M | POS-04 | Done (PR #42) |
| DSH-05 | Inventory officer dashboard | M | PUR-04 | Done (PR #42) |
| RPT-01 | Daily / monthly sales reports | M | DSH-01 | Done (PR #41) |
| RPT-02 | Profit & loss | M | FIN-04 | Done (PR #39) |
| RPT-03 | Purchase and supplier reports | M | FIN-03 | Done (PR #54) |
| RPT-04 | Inventory: stock summary, low stock, movements, valuation, rejections | M | INV-04 | Done (PR #55) |
| RPT-05 | Employee sales and returns reports | M | RET-01 | Done (PR #56) |
| RPT-06 | Excel export (ClosedXML) + print layouts | M | RPT-01 | Done (PR #57) |
| SYS-01 | Audit log viewer | M | FND-03 | Done (PR #48) |
| SYS-02 | Notifications (bell, list, mark read) | M | UI-02 | Done (PR #19) |
| SYS-03 | Settings page (VAT, discount limit, variance threshold, payment methods, registers) + health check (ledger reconciliation) | M | INV-01 | Done (PR #51): settings + health check |
| SYS-03b | Payment methods and cash registers management | S | SYS-03 | Done (PR #52) |
| SYS-04 | Password reset by email | S | FND-06 | Todo |
| AI-01 | AI assistant tool layer (read-only business queries, role-filtered) | S | RPT-04 | Todo |
| AI-02 | AI assistant UI + `AIQueryLogs` | S | AI-01 | Todo |

## Quality and release
| ID | Task | Pri | Depends on | Status |
|---|---|---|---|---|
| QA-01 | Authorization matrix integration tests (all roles × all areas) | M | all modules | Done (PR #58) |
| QA-02 | Supplier isolation tests | M | SUP-03 | Done (PR #59) |
| QA-03 | Ledger and payment reconciliation tests | M | RET-02 | Done (PR #60) |
| QA-04 | Query/performance review (N+1, indexes, paging) | M | RPT-05 | Done (PR #61) |
| QA-05 | Responsive and print review | M | all UI | Done (PR #62) |
| DOC-01 | README: install, Docker SQL, migrations, dev credentials | M | FND-08 | InProgress (setup, one-click Mac start script, database, sign-in and dev accounts documented) |
| DOC-02 | Module documentation + known limitations | M | QA-* | Todo |
| DOC-03 | Release notes and release-readiness checklist | M | DOC-02 | Todo |
