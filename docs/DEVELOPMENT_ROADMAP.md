# GarmentsPOS — Development Roadmap

> Status: **Proposed — awaiting owner approval** · Prepared 2026-12-11 (Asia/Dhaka)
> Deadline: **2027-01-04** · Working window: 09:00–17:00 Asia/Dhaka · Task-level status lives in [`TASK_BACKLOG.md`](../TASK_BACKLOG.md)

## 1. Honest scope assessment

From approval (2026-12-11) to the deadline is about **24 working days** for 16 modules, five role areas, a POS, reports and tests. That is tight. The plan therefore:

1. Builds the **money and stock core first** (catalog → purchasing → receiving → inventory → POS → payments → returns), because everything else reads from it.
2. Marks each item **Must** (required for a usable release on 2027-01-04) or **Stretch** (built if time allows, otherwise documented as remaining work).
3. Never trades correctness for breadth: a module only counts as done when its tests pass.

## 2. Phases and target dates

| Phase | Dates (target) | Outcome | Backlog IDs |
|---|---|---|---|
| **1. Planning** | Dec 11 | These five documents approved | PLN-01 |
| **2. Foundation** | Dec 12 – Dec 14 | Solution + projects, CI, DbContext, conventions, interceptors, Identity, roles, permissions, login/logout/access denied, idempotent seeding, Docker SQL setup in README | FND-01 … FND-08 |
| **3. UI foundation** | Dec 14 – Dec 16 | Design tokens, `_AppLayout`, `_PosLayout`, `_AuthLayout`, sidebar/top bar, reusable partials, toast system, five role dashboards as shells (no fake numbers — empty states until data exists) | UI-01 … UI-06 |
| **4a. Catalog & parties** | Dec 16 – Dec 18 | Lookups, products, variant matrix generator (sizes × colours), SKU/barcode, images; suppliers; customers; employees; user management | CAT-01 … CAT-05, PPL-01 … PPL-04 |
| **4b. Purchasing & receiving** | Dec 18 – Dec 22 | PO lifecycle + approvals, supplier portal (POs, shipments), GRN with inspection, `StockService`, stock ledger, rejections, opening balances | PUR-01 … PUR-05, INV-01 … INV-04, SUP-01 … SUP-03 |
| **4c. POS & finance** | Dec 22 – Dec 27 | Cash registers, POS screen, checkout transaction, invoice print, invoice history, payments & allocations, due collection, supplier payments, expenses, sale cancellation | POS-01 … POS-07, FIN-01 … FIN-04 |
| **4d. Returns** | Dec 27 – Dec 29 | Sales returns, purchase returns, stock adjustments with approval | RET-01 … RET-02, INV-05 |
| **4e. Dashboards, reports, system** | Dec 29 – Jan 2 | Real-data dashboards per role, core reports with date filters + print + Excel, audit log viewer, notifications | DSH-01 … DSH-05, RPT-01 … RPT-06, SYS-01 … SYS-03 |
| **5. Hardening** | Jan 2 – Jan 3 | Authorization matrix tests, concurrency tests, ledger reconciliation, query review, responsive pass, bug fixes | QA-01 … QA-05 |
| **6. Release readiness** | Jan 4 | Regression run, README/install/migration docs, credentials doc, known limitations, release notes. **No automatic merge to `main`** | DOC-01 … DOC-03 |

**Stretch** (after the must-haves, in this order): stock transfers between warehouses (INV-06), supplier payment history page polish (SUP-04), AI assistant (AI-01 … AI-02), password reset by email (SYS-04), held/parked sales (POS-08), exchange screen (RET-03).

## 3. Dependency order

```mermaid
flowchart LR
    FND[Foundation: DB, Identity, permissions] --> UI[UI shell]
    FND --> CAT[Catalog & parties]
    UI --> CAT
    CAT --> PUR[Purchase orders]
    PUR --> SUP[Supplier portal]
    PUR --> GRN[Goods receiving]
    CAT --> STK[StockService + ledger]
    STK --> GRN
    STK --> POS[POS checkout]
    FIN0[Payments + registers] --> POS
    GRN --> PRET[Purchase returns]
    POS --> SRET[Sales returns]
    GRN --> SPAY[Supplier payments]
    POS --> DSH[Dashboards & reports]
    GRN --> DSH
    DSH --> AI[AI assistant - stretch]
```

## 4. Definition of done (every task)

- Builds with no new warnings; `dotnet test` green.
- Unit tests for every business rule touched; integration test for every new workflow endpoint that moves stock or money.
- Authorization: new endpoints carry a permission policy and appear in the authorization matrix test.
- No hard-coded dashboard numbers, no placeholder buttons.
- Migration reviewed; no destructive change without a note.
- Docs and tracking files updated (`DEVELOPMENT_PROGRESS.md`, `TASK_BACKLOG.md`, `DAILY_DEVELOPMENT_LOG.md`, `GITHUB_DELIVERY_LOG.md`).
- Delivered as a `claude/<feature>` branch with a PR to `develop`; never merged by the agent.

## 5. Test strategy

| Layer | Focus | Tooling |
|---|---|---|
| Unit | `PricingCalculator` (discount proration, VAT, rounding), PO state machine, returnable-quantity rules, average-cost formula, permission map | xUnit |
| Integration | Checkout end-to-end, oversell under 10 parallel checkouts, GRN posting, returns, cancellation reversal, payment allocation, supplier isolation, authorization matrix | xUnit + `WebApplicationFactory` + Testcontainers SQL Server |
| Data integrity | Ledger reconciliation (`StockBalances` vs Σ transactions), `Sales.PaidAmount` vs Σ allocations | Integration test + admin health page |
| Manual | POS keyboard/barcode flow, print layouts, responsive layouts | Checklist in PR description |

## 6. Prerequisites from the owner

1. **Approve** (or amend) these planning documents.
2. Answer the open questions in PROJECT_ARCHITECTURE §10, or accept the recommended defaults.
3. On the development Mac: free disk space (the local workspace needs ~17 GB), install the **.NET 10 SDK** and **Docker Desktop** (for SQL Server 2022).
4. Confirm GitHub Actions may run on the repository (for CI on PRs).
