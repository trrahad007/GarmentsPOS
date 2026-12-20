# GarmentsPOS — Business Workflows

> Status: **Approved by owner 2026-12-11** · Prepared 2026-12-11 (Asia/Dhaka)
> Every workflow below names the service that owns it, the transaction boundary, the stock and money effects, and the rules that must be enforced on the server.

## 0. Non-negotiable rules

| # | Rule | Enforced by |
|---|---|---|
| R1 | A product variant = one product × one size × one colour | UQ `(ProductId, SizeId, ColorId)` |
| R2 | SKU and barcode are unique | Unique indexes + service pre-check with friendly message |
| R3 | Purchase orders never change stock | `PurchaseOrderService` has no dependency on `StockService` |
| R4 | Only **accepted** received goods increase stock | `GoodsReceiptService.PostAsync` |
| R5 | Rejected goods are recorded separately and never enter sellable stock | `Rejections` table |
| R6 | Every stock change writes a `StockTransaction` | `StockService` is the only writer of `StockBalances` |
| R7 | Sales validate available stock atomically | Conditional `UPDATE … WHERE QuantityOnHand >= qty` |
| R8 | Payments support partial settlement | `Payments` + `PaymentAllocations` |
| R9 | Returns reference the original transaction **line** | `SaleLineId` / `GoodsReceiptLineId` FKs |
| R10 | Supplier users see only their own supplier's data | Supplier ID from claims, applied in every portal query |
| R11 | Sensitive actions are authorised on the server | Permission policies on every action; service re-checks ownership |
| R12 | Financial records are never deleted | Interceptor blocks deletes; cancel/void/reverse instead |

## 1. Purchase workflow (PO → receipt → payable)

**Owner:** `PurchaseOrderService`, `SupplierPortalService`, `GoodsReceiptService`

```mermaid
stateDiagram-v2
    [*] --> Draft: Manager / Inventory Officer creates
    Draft --> PendingApproval: Submit
    PendingApproval --> Approved: Manager approves
    PendingApproval --> Rejected: Manager rejects (reason)
    Rejected --> Draft: Edit & resubmit
    Approved --> SupplierConfirmed: Supplier confirms
    Approved --> SupplierRejected: Supplier rejects (reason)
    SupplierConfirmed --> PartiallyReceived: GRN posted, lines outstanding
    SupplierConfirmed --> Received: GRN posted, all lines complete
    Approved --> PartiallyReceived: GRN posted without online confirmation
    Approved --> Received: GRN posted without online confirmation
    PartiallyReceived --> Received
    PartiallyReceived --> Closed: Manager short-closes remainder
    Received --> Closed
    Draft --> Cancelled
    PendingApproval --> Cancelled
    Approved --> Cancelled
    SupplierConfirmed --> Cancelled: only if nothing received
```

| Step | Actor | What happens | Rules |
|---|---|---|---|
| 1. Create | Manager, Inventory Officer | Pick active supplier, deliver-to warehouse, expected date, lines (variant, qty, unit cost). Totals computed server-side | Supplier and variants must be active; qty > 0; cost ≥ 0; no duplicate variant lines |
| 2. Submit | Creator | `Draft → PendingApproval`; managers notified | Must have ≥ 1 line |
| 3. Approve / reject | Manager | Approve: `Approved`, supplier users notified. Reject: reason required, back to creator | Optional setting blocks self-approval; RowVersion prevents double approval |
| 4. Supplier response | Supplier | Confirm, or reject with reason | Only for own supplier's POs in `Approved` |
| 5. Shipment | Supplier | Adds `SupplierShipment` (reference, carrier, expected arrival); status updates Dispatched → InTransit | Only on `SupplierConfirmed` / `PartiallyReceived` POs |
| 6. Receive | Inventory Officer, Manager (`purchasing.receive`) | Opens **Receive goods** on the PO; per line enters **accepted** and **rejected** (received = their sum) + reason + notes, and the supplier's invoice/challan number. Saving posts the receipt (v1 keeps no GRN drafts). Evidence photos come with PUR-04b | Order must be `Approved`, `SupplierConfirmed` or `PartiallyReceived` (goods arriving count as confirmation, so suppliers without a portal login still work); `accepted + rejected = received`; cumulative received ≤ ordered (over-delivery refused; surplus must be handled as a new PO); a rejection needs a reason; an invoice number is received once per supplier; the PO `Version` from the form must still be current |
| 7. Post GRN | (same step) | **One transaction**: number GRN; for each line `StockService.Increase(accepted, GoodsReceipt)`; recompute average cost; create `Rejections` rows for rejected qty (managers notified); update PO line received/accepted totals and PO status; set `AcceptedTotal` (payable). Any failure rolls everything back | Posted GRNs are immutable; corrections go through purchase return or adjustment |
| 8. Pay supplier | Manager | `Payment` (Outbound) allocated across one or more posted GRNs | Allocation ≤ outstanding on each GRN; total allocations = payment amount. *FIN-03:* `SupplierAccountService.PayAsync` settles the oldest receipts first (or one receipt from its page); cash goes out of the payer's open register when they have one (never more than it holds), otherwise it is recorded as paid from the office; each payment has an A4 payment voucher |

Stock effect: **only step 7**, and only the accepted quantity.

## 2. Sales / POS workflow

**Owner:** `CashRegisterService`, `CheckoutService`, `PricingCalculator`, `StockService`, `PaymentService`

| Step | What happens | Rules |
|---|---|---|
| 1. Open register | Employee picks a register, enters opening float → `CashRegisterSession` (Open) | One open session per register and per employee. POS screen is blocked without an open session |
| 2. Find products | Search by name/SKU, scan barcode (exact match adds 1 unit), filter by category; product cards show variant chips (size × colour) with stock in the register's warehouse | Inactive variants hidden; out-of-stock shown disabled |
| 3. Build cart (client) | Qty +/−, line discount (amount or %), invoice discount, customer (search / quick-add / walk-in) | Client totals are a **preview only** |
| 4. Price preview | Optional `POST /Sales/Pos/Preview` returns server-calculated totals for display | Same `PricingCalculator` as checkout |
| 5. Payment | One or more tenders (e.g. 2,000 cash + 1,500 bKash with TrxID). Change is computed for cash | Card/MFS require reference. Paid > total only with cash (change returned) |
| 6. Checkout | `POST /Sales/Pos/Checkout` (antiforgery + idempotency key) | See transaction below |
| 7. Invoice | Redirect/open printable invoice (80 mm thermal and A4 print styles) | Re-print available from invoice history. *POS-05:* the sale-complete panel opens `/Sales/Invoices/{id}/print?paper=Receipt&auto=true` (prints on load); history at Sales → Invoices. Receipts show cash handed over and change (`Sale.ChangeGiven`) |

**Checkout transaction (single DB transaction):**

1. Re-load variants, current `SellingPrice` and `AverageCost`; reject inactive items.
2. Validate discounts against the employee's limit (setting); above limit requires a manager override (manager credentials entered in a modal, verified server-side, stored as `DiscountApprovedById`).
3. Compute lines → `LineTotal`, prorate invoice discount into `InvoiceDiscountShare` by line value, compute VAT, `NetUnitPrice`, `GrandTotal` (rounded to 2 dp; final rounding difference absorbed by the largest line). All of this is `PricingCalculator` (POS-02): prices are VAT-inclusive, VAT = total × rate / (100 + rate); a line discount is an amount or a % of the line's gross, the invoice discount an amount or a % of the total after line discounts, shared in proportion to each line's amount after its own discount; rounding differences go to the largest line (first of equals), so shares and line VAT always add up exactly; `NetUnitPrice` = line total / quantity to 4 dp. The discount limit (step 2) is compared in taka — limit × amount rounded to the paisa — never with rounded percentages.
4. Validate due: if paid < total → customer must be a registered customer, and (existing due + new due) ≤ `CreditLimit`.
5. Generate `InvoiceNumber`.
6. Insert `Sale` + `SaleLines` (with `UnitCost` snapshot).
7. For each line ordered by `VariantId`: `StockService.Decrease(qty, Sale)` — any failure rolls back everything and returns which item is short.
8. Insert `Payments` (Inbound, linked to session and customer) + `PaymentAllocations` to the sale; set `PaidAmount`, `DueAmount`.
9. Commit. Write audit entry. Duplicate submits with the same idempotency key return the original sale.

*Implementation (POS-04):* `CheckoutService.CheckoutAsync`. Tenders: card/mobile/bank can't exceed the total; cash beyond what's left after them is change (cash payment recorded = cash applied). A credit sale may have no money down if the customer's limit allows. Stock is taken from the cashier's open register's warehouse. Payments go through `PaymentService` inside the same transaction (allocation target `Sale`), and the register's expected cash = float + posted cash in − cash out through the session.

**Collecting a due later:** Inbound payment allocated to one or more of the customer's sales with due > 0 (oldest first by default).

*Implementation (FIN-02):* `CustomerAccountService.CollectAsync` (permission `customers.dues.collect`): amount ≤ total due (or the chosen invoice's due), oldest invoices first, one payment through `PaymentService`; cash goes into the collector's own open register (refused without one), card/mobile need their reference. Pages: customer → Account panel → **Collect payment**, the invoice page's **Collect due** (that invoice only), money receipt (80 mm), and **Statement** (sales and refunds as debits; payments and cancellations as credits; running balance that ends at what the customer owes).

**Sale cancellation** (Manager, permission `Sales.Cancel`; same business day by default):
1. Sale must be `Completed` with no returns.
2. One transaction: stock `Increase(SaleCancellation)` for every line; for each payment allocation create an Outbound refund payment (cash refunds hit the current open session); sale → `Cancelled` with reason. Nothing is deleted.

*Implementation (POS-06):* `SaleCancellationService` (invoice page → "Cancel this sale", reason required, version-checked). Same day only unless setting `Sales.CancelSameDayOnly` is `false`; refused once anything was returned. Stock goes back to the sale's warehouse at each line's recorded cost (average cost blended back). Each posted inbound payment is refunded in full by its own method (reference `Refund of PAY-…`); cash comes out of the register that took the sale while it is still open, otherwise the manager's own open register, and never more than that drawer should hold. The sale keeps its totals; `PaidAmount` becomes 0 (received − refunded), `DueAmount` 0. Payments of a cancelled sale can't be voided or added to.

**Close register:** System shows expected cash (float + cash in − cash out − cash expenses); employee enters counted cash; variance recorded; session `Closed`; managers notified when |variance| > threshold (`Sales.RegisterVarianceThreshold`, default ৳100). A manager can close a session left open by someone else, with a reason (stored as `ForceCloseReason`). *POS-01 status:* only the opening float exists so far, so expected cash = float; cash payments (POS-04, FIN-01) and cash expenses (FIN-04) are added in `CashRegisterService` when they exist. A login must be linked to an employee to open a register.

## 3. Sales return workflow

**Owner:** `SalesReturnService`

| Step | What happens | Rules |
|---|---|---|
| 1. Find invoice | By invoice number or customer phone | Sale must be `Completed` |
| 2. Select lines | Shows each line with sold, already returned and returnable qty | Returnable = `Quantity − QuantityReturned` |
| 3. Condition | Per line: **Resellable** or **Damaged** (+ reason) | |
| 4. Refund amount | Server computes `qty × NetUnitPrice` (includes the line's share of invoice discount and VAT) | Never a client-entered amount |
| 5. Approval | Auto-approved within the return window and under the refund limit; otherwise `PendingApproval` for a Manager | Sales employees cannot approve their own pending returns |
| 6. Complete | One transaction: Resellable → `StockService.Increase(SalesReturn)`; Damaged → `Rejections` row (no stock change); increment `SaleLine.QuantityReturned`; refund either **ReduceDue** (first reduces outstanding due on the sale) or **CashOrOriginal** (Outbound payment allocated to the return, through the open register session for cash) | Refund cannot exceed amount actually paid + due reduced |
| 7. Document | Printable return slip `SR-2026-000001` | |

Exchanges are handled as a return + a new sale in the same counter visit. *RET-03:* the Exchange screen (`ExchangeService`) does both in **one transaction**: the return is priced and completed by `SalesReturnService` (it must auto-complete: within the window and limit, else it is refused and done as a separate return), its money refund is paid as **exchange credit** (internal payment method `EXCHANGE`, no cash moves, never offered on forms and refused by `PaymentService` unless the caller allows it) and that credit pays for the new sale (`CheckoutService`, today's prices, the original customer); the customer pays any difference by any method (cash gives change). New items must cost at least the credit (a smaller exchange is a return with a refund). `SalesReturn.ExchangeSaleId` links the two.

*Implementation (RET-01):* `SalesReturnService`. Find by exact invoice number (any sale, `sales.returns.create`). Returnable = sold − returned − quantities in pending returns. Refund per line = Round(qty × `NetUnitPrice`); the last units of a line refund exactly what is left of its `LineTotal`. Auto-complete when today ≤ sale date + `Sales.ReturnWindowDays` (default 7) and refund ≤ `Sales.ReturnAutoApproveLimit` (default ৳3,000); otherwise `PendingApproval`, managers notified, approval by a holder of `sales.returns.approve` who didn't take it (rejection needs a reason). Completion (one transaction): sale lines' `QuantityReturned`, resellable → `StockService.Increase(SalesReturn)` at the line's cost (average cost blended), damaged → `Rejections`; refund reduces the sale's due first (`Sale.DueReducedByReturns`), the rest is an outbound payment allocated to the return (`SalesReturn.RefundPaid` cache) by the chosen method — cash from the completer's own open register, never more than it holds. A sale with returns (or pending ones) can't be cancelled; a cancelled sale takes no returns.

## 4. Purchase return workflow

**Owner:** `PurchaseReturnService`

Two cases share one document:

| Case | Source | Stock effect |
|---|---|---|
| A. Return of goods already in stock (found defective later) | Lines from a posted GRN | Stock **decreases** on approval |
| B. Return of goods rejected at receiving | Lines linked to a `Rejection` (Disposition Pending) | **No** stock change (never entered stock); rejection disposition → `ReturnToSupplier` |

| Step | What happens | Rules |
|---|---|---|
| 1. Create | Inventory Officer selects a posted GRN, lines and quantities, reason | Returnable = accepted − previously returned (case A) or rejection qty − resolved (case B) |
| 2. Submit / approve | Manager approves or rejects | |
| 3. Post on approval | One transaction: case A `StockService.Decrease(PurchaseReturn)` (fails cleanly if stock was sold meanwhile); case B update rejection; `TotalAmount` reduces supplier payable | |
| 4. Settlement | Supplier credit reduces future payables automatically; a cash refund from the supplier is an **Inbound** payment allocated to the purchase return | |
| 5. Dispatch | Mark `Dispatched` with reference | |

*RET-02 implementation:* `PurchaseReturnService` (`purchasing.returns.create` to request and dispatch: Manager, InventoryOfficer; `purchasing.returns.approve` to decide: Admin, Manager; the requester can't approve their own when `Purchasing.BlockSelfApproval` is on). Requests go straight to `PendingApproval` (no drafts), get a `PR-yyyy-######` number in the save transaction, claim the receipt's version and notify managers. Pending returns reserve their quantities; a rejected return frees them. Approval is one transaction: case A lines leave stock with `PurchaseReturn` movements at the GRN line cost (average cost unchanged; refused with nothing changed if the goods were sold meanwhile) and `CreditAmount` (Σ case A qty × cost) is added to `GoodsReceipt.ReturnedAmount`; case B lines add a `ReturnToSupplier` `RejectionResolution` (no credit: rejected goods were never owed). Payables everywhere are `AcceptedTotal − ReturnedAmount − PaidAmount`; a return larger than what is still owed on its receipt leaves a supplier credit that lowers the total that can be paid. The supplier statement lists approved returns as credits. Cash refunds from suppliers (step 4, inbound payments to a purchase return) are not built yet.

## 5. Inventory operations

| Operation | Owner | Rules |
|---|---|---|
| **Stock adjustment** | Inventory Officer requests, Manager approves | Reason mandatory. Negative adjustment cannot exceed on-hand. Posted as `AdjustmentIn/Out`. Damaged items found in stock can be moved to `Rejections` via an adjustment. *INV-05:* `StockAdjustmentService`; reasons CountCorrection, Damage and LossOrTheft (out only), Found (in only), Other; lines by SKU or barcode with a signed change; on-hand checked at request and again at approval; never decided by the requester; approval posts all lines by variant at the current average cost in one transaction; damaged goods can be held in `Rejections` (source `StockAdjustment`) instead of written off |
| **Stock transfer** | Inventory Officer | One transaction: `TransferOut` from source + `TransferIn` to destination; both must succeed. *INV-06:* `StockTransferService`, posted on save (no approval), lines by SKU or barcode; stock rows touched in (variant, warehouse) order so opposite transfers can't deadlock; average cost unchanged; mistakes undone once with "Move everything back" (a reverse transfer that references the original) |
| **Rejection disposition** | Inventory Officer | Pending → ReturnToSupplier (via purchase return), Scrapped (write-off, recorded for reports), RepairedAndRestocked (`StockService.Increase(RejectionRestock)`, requires Manager). *INV-04:* `RejectionService` resolves a rejection in parts: each part is a `RejectionResolution` (quantity, outcome, notes required, the variant's average cost as its value); `Rejection.QuantityResolved` keeps the total and its version stops two people resolving the same goods. Restock goes into the rejection's warehouse at the current average cost (no change to the average). A rejection fully resolved one way takes that disposition; mixed outcomes keep `Pending` on the row and show as "Dealt with" |
| **Reorder alerts** | System | When a decrease drops on-hand (all sellable warehouses) to ≤ `ReorderLevel`, notify Inventory Officers and Managers once per crossing |
| **Opening balance** | Admin/Manager, setup only (`inventory.opening`) | Posted as `OpeningBalance` transactions per product and warehouse, all lines in one transaction; once per variant and warehouse; unit cost feeds the weighted average cost; disabled once any sale exists (a settings switch to re-enable comes with SYS-03) |

## 6. Expenses

Manager records expense (category, amount, date, method, description). If paid in cash from a drawer, it is linked to the open register session and reduces expected cash. Mistakes are **voided** with a reason, never deleted or edited after posting.

*FIN-04 implementation:* `ExpenseService` (`finance.expenses.manage` to record, void and manage categories: Manager; `finance.balances.view` to read: Admin, Manager). Numbers `EXP-yyyy-######` in the save transaction; amount 2 dp; date not in the future; description required; reference required when the payment method says so. "Cash from the register" is only offered for cash and only from the recorder's own open session, never more than it should hold; it lowers `CashSummary.Expenses` (expected cash). Voiding while that session is open puts the cash back; once the session is closed, a later void leaves its counted figures unchanged. Categories (`ExpenseCategories`, seeded) can be added, renamed and switched off, never removed.

## 7. Supplier portal

| Supplier can | Cannot |
|---|---|
| See POs for their supplier in `Approved` and later states | See drafts, other suppliers' POs, internal notes, sales, customers, employees, stock levels |
| Confirm/reject approved POs | Edit quantities or prices (reject with reason and ask for a revised PO instead) |
| Add and update shipments | Create GRNs or change received quantities |
| See their GRNs (accepted/rejected qty + reasons), purchase returns, payments and outstanding balance | See other suppliers' balances or internal cost averages |

The supplier ID always comes from the signed-in user (`SupplierId` claim). Any record whose `SupplierId` does not match returns **404** (not 403), so record existence is not revealed.

## 8. Notifications triggered by workflows

| Event | Recipients |
|---|---|
| PO submitted | Managers |
| PO approved / rejected | Creator; supplier users (approved only) |
| Supplier confirmed / rejected / shipment added | Creator, Inventory Officers, Managers |
| GRN posted with rejections | Managers |
| Low stock crossing | Inventory Officers, Managers |
| Sales return pending approval | Managers |
| Register closed with variance over threshold | Managers |
| User locked out | Admins |

## 9. Dashboards and reports: definitions

So every number means the same thing everywhere:

| Metric | Definition |
|---|---|
| Sales (revenue) | Σ `GrandTotal − TaxTotal` of `Completed` sales in the Dhaka business-date range, minus completed sales returns (net of tax) in the same range |
| Gross profit | Net revenue − cost of goods sold: Σ sale-line `UnitCost × Quantity` of those sales, less Σ return-line `UnitCost × Quantity` of the returns counted (so a return reverses its cost on the same day as its revenue) |
| Stock losses | Approved stock adjustments at their posted cost (found goods count as gains; damaged goods held in Rejections are left out until scrapped) + scrapped rejection resolutions from the shop's own stock or customer returns (goods refused at receiving were never paid for) |
| Net profit | Gross profit − stock losses − posted expenses dated in the range (always shown; the expenses line says when none were recorded) |

*RPT-02:* `ProfitAndLossService` implements these lines; returns count on the day they were completed (approval day when a manager approved them), net of their share of the sale line's VAT; cancelled sales are left out entirely.
| Purchases | Σ `AcceptedTotal` of posted GRNs in range − approved purchase returns |
| Inventory value | Σ `QuantityOnHand × AverageCost` |
| Customer dues | Σ `DueAmount` of completed sales |
| Supplier payables | As defined in DATABASE_DESIGN §3.6 |

Date filters: Today, Yesterday, Last 7 days, Last 30 days, This month, Previous month, Custom — all resolved in Asia/Dhaka.
