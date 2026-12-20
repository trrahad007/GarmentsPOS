# GarmentsPOS — Roles and Permissions

> Status: **Approved by owner 2026-12-11** · Prepared 2026-12-11 (Asia/Dhaka)

## 1. Model

- **Roles** (ASP.NET Core Identity): `Admin`, `Manager`, `SalesEmployee`, `InventoryOfficer`, `Supplier`. A user normally has exactly one role.
- **Permissions** are string constants (`Permissions.Sales.Cancel = "sales.cancel"`). Each controller action is protected by a policy of the same name: `[Authorize(Policy = Permissions.Sales.Cancel)]`.
- **Role → permission map** lives in code (`RolePermissionMap`) for v1 and is added to the auth cookie as `permission` claims at sign-in. Moving it to `AspNetRoleClaims` for runtime editing is a later, contained change.
- **Resource-level checks** run in services, not only in attributes: supplier ownership, "own records only" for sales employees, "cannot approve own request".
- **Area guard**: each MVC Area also carries a role-level `[Authorize]` as a second layer.
- **Supplier logins follow their supplier**: a portal login works only while its supplier is active and not removed (`AccountStatus`); deactivating a supplier refuses new sign-ins and ends open sessions at the next security-stamp check (≤ 5 minutes).
- Deactivated users (`IsActive = false`) are rejected at sign-in **and** on the next request (security stamp revalidated every 5 minutes).

## 2. Role summaries

| Role | Purpose | Landing page |
|---|---|---|
| **Admin** | System administration: users, employees, catalog configuration, suppliers, settings, audit. Read access to all business data | `/Admin/Dashboard` |
| **Manager** | Runs the business: approvals, purchasing, finance, reports, overrides | `/Manager/Dashboard` |
| **SalesEmployee** | Counter sales: register, POS, own invoices, returns within limits, customers | `/Sales/Pos` (dashboard one click away) |
| **InventoryOfficer** | Receiving, inspection, stock, rejections, purchase requests | `/Inventory/Dashboard` |
| **Supplier** | External portal: own POs, shipments, receipts, payments | `/Supplier/Dashboard` |

## 3. Permission matrix

✅ allowed · 🔸 allowed with a restriction (see note) · — not allowed

### Administration

| Permission | Admin | Manager | Sales | Inventory | Supplier |
|---|:-:|:-:|:-:|:-:|:-:|
| users.view / users.manage (create, edit, roles, activate, reset password) | ✅ | — | — | — | — |
| employees.view | ✅ | ✅ | — | — | — |
| employees.manage | ✅ | — | — | — | — |
| settings.manage (VAT, limits, return window, payment methods) | ✅ | 🔸¹ | — | — | — |
| audit.view | ✅ | 🔸² | — | — | — |
| system.health (ledger reconciliation, backups status) | ✅ | — | — | — | — |

¹ Manager may edit business settings (discount limits, return window, payment methods) but not security settings (lockout, password policy).
² Manager sees audit entries for business records only (sales, purchasing, stock, finance), not user-administration entries.

### Catalog and parties

| Permission | Admin | Manager | Sales | Inventory | Supplier |
|---|:-:|:-:|:-:|:-:|:-:|
| catalog.view | ✅ | ✅ | ✅ | ✅ | — |
| catalog.manage (groups, categories, brands, sizes, colours, products, variants, barcodes) | ✅ | ✅ | — | 🔸³ | — |
| catalog.prices.edit (selling price) | ✅ | ✅ | — | — | — |
| suppliers.view | ✅ | ✅ | — | ✅ | — |
| suppliers.manage | ✅ | ✅ | — | — | — |
| customers.view | ✅ | ✅ | ✅ | — | — |
| customers.manage (create/edit) | ✅ | ✅ | ✅ | — | — |
| customers.creditlimit.edit | ✅ | ✅ | — | — | — |

³ Inventory Officer may add variants and barcodes to existing products and set reorder levels; not selling prices.

### Purchasing

| Permission | Admin | Manager | Sales | Inventory | Supplier |
|---|:-:|:-:|:-:|:-:|:-:|
| purchasing.po.view | ✅ | ✅ | — | ✅ | 🔸⁴ |
| purchasing.po.create (draft + submit) | ✅ | ✅ | — | ✅ | — |
| purchasing.po.approve | ✅ | ✅ | — | — | — |
| purchasing.po.cancel / short-close | ✅ | ✅ | — | — | — |
| purchasing.po.respond (confirm/reject) | — | — | — | — | 🔸⁴ |
| purchasing.shipment.manage | — | — | — | — | 🔸⁴ |
| purchasing.receive (create + post GRN) | — | ✅ | — | ✅ | — |
| purchasing.returns.create | — | ✅ | — | ✅ | — |
| purchasing.returns.approve | ✅ | ✅ | — | — | — |

⁴ Own supplier's records only, and only POs at `Approved` or later.

### Inventory

| Permission | Admin | Manager | Sales | Inventory | Supplier |
|---|:-:|:-:|:-:|:-:|:-:|
| inventory.view (stock, movements) | ✅ | ✅ | 🔸⁵ | ✅ | — |
| inventory.adjust.request | — | ✅ | — | ✅ | — |
| inventory.adjust.approve | ✅ | ✅ | — | — | — |
| inventory.transfer | — | ✅ | — | ✅ | — |
| inventory.rejections.manage | — | ✅ | — | ✅ | — |
| inventory.rejections.restock | ✅ | ✅ | — | — | — |
| inventory.valuation.view (costs) | ✅ | ✅ | — | ✅ | — |
| inventory.opening (opening stock, setup only) | ✅ | ✅ | — | — | — |

⁵ Sales employees see available quantities on the POS only; no cost data, no movement history.

### Sales and POS

| Permission | Admin | Manager | Sales | Inventory | Supplier |
|---|:-:|:-:|:-:|:-:|:-:|
| register.operate (open/close own session) | — | ✅ | ✅ | — | — |
| register.view.all (all sessions, variances) | ✅ | ✅ | — | — | — |
| sales.pos (checkout) | — | ✅ | ✅ | — | — |
| sales.view.own | — | ✅ | ✅ | — | — |
| sales.view.all | ✅ | ✅ | — | — | — |
| sales.discount.override (above employee limit) | — | ✅ | — | — | — |
| sales.cancel | — | ✅ | — | — | — |
| sales.returns.create | — | ✅ | ✅ | — | — |
| sales.returns.approve | — | ✅ | 🔸⁶ | — | — |
| customers.dues.collect | — | ✅ | ✅ | — | — |

⁶ Sales employees' returns auto-approve only inside the return window and refund limit; anything else waits for a Manager. Nobody approves their own pending return.

### Finance

| Permission | Admin | Manager | Sales | Inventory | Supplier |
|---|:-:|:-:|:-:|:-:|:-:|
| finance.payments.view | ✅ | ✅ | — | — | 🔸⁴ |
| finance.supplierpayments.create | — | ✅ | — | — | — |
| finance.payments.void | — | ✅ | — | — | — |
| finance.expenses.manage (create, void) | — | ✅ | — | — | — |
| finance.balances.view (customer dues, supplier payables) | ✅ | ✅ | — | — | 🔸⁴ |

### Reports, dashboards and assistant

| Permission | Admin | Manager | Sales | Inventory | Supplier |
|---|:-:|:-:|:-:|:-:|:-:|
| reports.sales | ✅ | ✅ | 🔸⁷ | — | — |
| reports.profit (P&L, gross profit) | ✅ | ✅ | — | — | — |
| reports.purchasing | ✅ | ✅ | — | ✅ | — |
| reports.inventory | ✅ | ✅ | — | ✅ | — |
| reports.employees | ✅ | ✅ | — | — | — |
| reports.export (Excel / print) | ✅ | ✅ | — | ✅ | — |
| assistant.use | ✅ | ✅ | — | — | — |

⁷ Personal sales summary only.

**Why Admin has no POS / approval permissions:** separation of duties. Admin manages the system and can see everything, but operational actions that move stock or money are done by the people accountable for them. If the shop owner is both, give that person both the Admin and Manager roles.

## 4. Resource-level rules

| Rule | Implementation |
|---|---|
| Supplier isolation | `ICurrentUser.SupplierId` from claim; every `SupplierPortal` query starts with `Where(x => x.SupplierId == currentSupplierId)`; mismatches return 404 |
| Sales employee sees own invoices | `SaleQueryService` adds `SalespersonId == currentEmployeeId` unless the user has `sales.view.all` (a login without an employee sees none; someone else's invoice is a 404). The invoice pages use the any-of policy `AnyPermissionPolicies.SalesHistory` (`sales.view.own` or `sales.view.all`). Invoice lookup **for a return** is allowed by exact invoice number for any sale |
| No self-approval of returns / adjustments | Approver ID ≠ requester ID checked in the service (`SalesReturnService.ApproveAsync/RejectAsync`: `return.self_approval`). Returns pages use the any-of policy `AnyPermissionPolicies.SalesReturns` (create or approve); salespeople see the returns they took, managers all |
| Register session ownership | Only the employee who opened a session can sell through or close it (a Manager may force-close with a reason). `CashRegisterService` checks this from `ICurrentUser.EmployeeId`; someone else's session behaves as missing (404). Admins enter the Sales area only for register sessions (`register.view.all`); they hold no selling permissions |
| Discount override | Manager credentials re-verified server-side via `SignInManager.CheckPasswordSignInAsync`; never a client flag |
| Mass assignment | ViewModels expose only editable fields; IDs of related records are re-validated against the current user's scope |

## 5. Account security

- Identity password policy: min 8 characters, upper, lower, digit; lockout after 5 failures for 15 minutes.
- Admin-initiated reset generates a one-time reset link (shown to the Admin in development; emailed when an email sender is configured). Users can change their own password; forced change on first login for seeded/admin-created accounts.
- Every login, failed login, lockout and logout is written to `UserActivityLogs`.
- Antiforgery tokens on all POST forms and AJAX calls (header `RequestVerificationToken`).
- Access denied → `/Account/AccessDenied`; unauthenticated → `/Account/Login?returnUrl=…` (local URLs only).

## 6. Tests that must exist

- Every Area returns 403/redirect for each non-permitted role (parameterised integration test over the matrix).
- Supplier A cannot read, confirm, or add a shipment to Supplier B's PO by changing the ID in the URL or form.
- Sales employee cannot cancel a sale, approve a return, or call the discount override endpoint.
- Deactivated user's existing cookie stops working.

## 7. Implementation (FND-05)

The matrix above is implemented in code; these files are the source of truth and tests lock them:

| Concern | Where |
|---|---|
| Permission codes | `Application/Security/Permissions.cs` (one policy per code) |
| Role → permission matrix | `Application/Security/RolePermissionMap.cs` (`RolePermissionMapTests`) |
| Claims in the sign-in cookie | `Infrastructure/Identity/ApplicationClaimsPrincipalFactory.cs`: roles, `gp:permission`, `gp:full_name`, `gp:employee_id`, `gp:supplier_id`, `gp:must_change_password`. Rebuilt at every security-stamp check (5 min), so role changes apply without re-login |
| Policies and deny-by-default | `Web/Authorization/AuthorizationSetup.cs`: fallback policy requires a signed-in user; only `[AllowAnonymous]` endpoints, static assets and `/health` are public |
| Area guards | `Web/Authorization/AreaAuthorizationConvention.cs` (below); an area without a guard fails at start-up |
| Convention test | `ControllerAuthorizationConventionTests`: every action declares `[AllowAnonymous]` or `[Authorize]`, policies are known permissions, `Roles = "…"` is not used |

**Refinements of the matrix made during implementation**

- Rows marked 🔸 became separate codes: `settings.business` / `settings.security`, `audit.view.business` / `audit.view.all`, `catalog.variants.manage` (footnote ³), `inventory.availability.view` (footnote ⁵, POS stock only), `reports.sales.own` (footnote ⁷).
- Supplier rows (footnote ⁴) are the `supplierportal.*` codes; staff roles never hold them.
- Each role has exactly one `dashboard.*` permission.
- `sales.returns.approve` is Manager only; a sales employee's in-window return is auto-approved by the service, not by a permission.

**Area guards** (second layer, role-based):

| Area | Roles admitted |
|---|---|
| Admin | Admin |
| Manager | Manager, Admin |
| Sales | SalesEmployee, Manager |
| Inventory | InventoryOfficer, Manager, Admin |
| Supplier | Supplier |
| Catalog | Admin, Manager, InventoryOfficer, SalesEmployee (pages then require `catalog.view` or `catalog.manage`) |
| People | Admin, Manager, InventoryOfficer, SalesEmployee (suppliers need `suppliers.view`, changes `suppliers.manage`; customers need `customers.view` / `customers.manage`, so sales staff reach customers only; credit limits need `customers.creditlimit.edit`, checked in `CustomerService`) |

## Audit log pages (SYS-01)

`/Administration/Audit` admits `audit.view.all` (Admin) and `audit.view.business` (Manager).
- Managers see business records only: catalog, stock, purchasing, sales, finance, customers and suppliers. User accounts, roles, employees and settings are left out, and opening one of those entries returns 404.
- The log is read-only for everyone.

## User management pages (PPL-04)

`/Admin/Users` needs `users.view` / `users.manage`, which only Admin holds, and the service checks the permission again.
- Staff logins other than Admin are linked to a current employee (one each). Supplier logins are linked to an active supplier.
- An administrator can't change their own role, deactivate themselves or reset their own password there (they use "Change password" instead).
- The last active administrator can't be removed.
