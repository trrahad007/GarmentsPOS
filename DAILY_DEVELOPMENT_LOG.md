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
