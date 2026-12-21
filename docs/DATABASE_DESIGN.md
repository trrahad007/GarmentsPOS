# GarmentsPOS — Database Design

> Status: **Approved by owner 2026-12-11** · Prepared 2026-12-11 (Asia/Dhaka)
> Engine: SQL Server 2022 · ORM: EF Core 10 (code-first migrations)

## 1. Review of the preliminary proposal

The proposed table list was a good starting point. These are the changes and why.

| Proposal | Change | Reason |
|---|---|---|
| `ItemVariants.ColorName` (free text) | **`Colors` lookup** + `ColorId` FK | "Navy", "navy " and "Navy Blue" would become three colours; filters and reports need a clean list |
| `Items.BrandName` (free text) | **`Brands` lookup** | Same as above; brand is a report dimension |
| `Sizes` with only a name | Add `SizeGroup` (Alpha, Waist, Kids, Shoe, Free) + `SortOrder` | S/M/L and 30/32/34 must sort correctly and only valid sizes should be offered per category |
| `Items` / `ItemVariants` | Renamed **`Products` / `ProductVariants`**; unique `(ProductId, SizeId, ColorId)` | Retail vocabulary; guarantees one variant per size/colour combination |
| `ItemVariants.CostPrice` (fixed) | **`AverageCost`** (moving weighted average, updated on receipt) + **`UnitCost` snapshot on every sale line** | Cost changes per purchase; profit reports need the cost at the moment of sale |
| `Purchases` + `PurchaseDetails` | Replaced by **`GoodsReceipts` + `GoodsReceiptLines`** (with Accepted/Rejected quantities and the supplier's invoice number) | A "purchase" only becomes real when goods arrive; one receipt record serves as both the inspection record and the supplier payable. Supports partial deliveries (many receipts per PO) |
| No delivery tracking | **`SupplierShipments`** | Supplier portal must submit shipment reference and expected date |
| `PurchaseReturnDetails` / `SalesReturnDetails` reference `VariantId` only | Lines reference the **original line** (`GoodsReceiptLineId` / `SaleLineId`) | Returnable quantity and refund price can only be validated against the exact original line |
| `Stock.QuantityReserved` | **Removed** for v1 | Nothing reserves stock: POS sells immediately and purchase returns deduct on approval with re-validation. Held sales (POS-08, tables `HeldSales`/`HeldSaleLines`: employee, optional customer, label, invoice discount, lines with quantity and taka line discount) deliberately reserve nothing and hold no prices; checkout re-validates. Re-add reservations if online orders arrive |
| `StockTransactions.QuantityIn/QuantityOut` | Single signed **`QuantityChange`** + **`BalanceAfter`** + `UnitCost` | Simpler sums, self-checking running balance, valuation history |
| `Payments` with `PartyType` + `PartyId` (no real FK) | **`Payments` + `PaymentAllocations`** with real nullable FKs and a CHECK constraint | Polymorphic IDs cannot be enforced by the database. Allocations let one payment settle several invoices and one invoice be settled by several payments (partial settlement) |
| Payment method as free text | **`PaymentMethods`** lookup (`IsCash` flag) | Configurable methods (Cash, Card, bKash, Nagad, Bank Transfer); cash drawer reconciliation needs to know which are cash |
| `CashRegisters` mixes terminal and shift | **`CashRegisters`** (terminal) + **`CashRegisterSessions`** (open/close, expected vs counted) | A register has many shifts; variance must be recorded per shift |
| `Expenses.ExpenseCategory` (text) | **`ExpenseCategories`** lookup | Reporting by category |
| No document numbering | **`DocumentSequences`** | Gap-tolerant, concurrency-safe numbers: `INV-2026-000001`, `PO-…`, `GRN-…`, `SR-…`, `PR-…`, `PAY-…` |
| No adjustments / transfers tables | **`StockAdjustments`**, **`StockTransfers`** (+ lines) | Adjustments need reason + approval; transfers need a document both sides reference |
| No settings | **`Settings`** (key/value, typed in code) | VAT rate, discount limits, return window, credit rules |
| `AuditLogs` with action only | Add `OldValues`, `NewValues` (JSON), `IpAddress`, `CorrelationId` | Real audit trail |
| No login history | **`UserActivityLogs`** | Admin "recent user activities" widget; logins, lockouts, password resets |
| No product images | **`ProductImages`** | POS product cards |
| No rejection reasons list | **`RejectionReasons`** lookup | Consistent reasons in reports (Damaged, Wrong size, Wrong colour, Stain, Short-shipped …) |

Kept as proposed (with audit fields added): `Employees`, `Customers`, `Suppliers`, `Warehouses`, `Sales`, `Expenses`, `Notifications`, `AIQueryLogs`, Identity tables.

## 2. Conventions

| Rule | Detail |
|---|---|
| Keys | `int IDENTITY` primary keys named `Id`; FKs named `<Entity>Id`. Identity tables keep `string` keys (GUID text) |
| Money | `decimal(18,2)`; costs and averages `decimal(18,4)`; percentages `decimal(5,2)`. **No `float`/`real`** |
| Quantities | `int` (garments are sold in whole units) |
| Time | `datetime2(3)`, **UTC**. Columns end in `At` (timestamps) or `Date` (business date, `date` type) |
| Text | `nvarchar` with explicit max lengths (names 150, codes 50, notes 1000) |
| Audit fields | `CreatedAt`, `CreatedById`, `UpdatedAt`, `UpdatedById` on every business table (set by interceptor) |
| Soft delete | `IsDeleted`, `DeletedAt`, `DeletedById` on master data (products, variants, customers, suppliers, employees, lookups) with an EF global query filter. Unique indexes on such tables are **filtered** `WHERE IsDeleted = 0` |
| Financial records | **Never deleted** (interceptor throws). Cancelled/voided via `Status` + reversal records |
| Active flag | `IsActive` is separate from `IsDeleted`: inactive = hidden from new transactions, still visible in history |
| Delete behaviour | `Restrict` (no cascade) for everything that carries business history; `Cascade` only from a document header to its own lines. Product images use `ClientNoAction` like other children of soft-deletable parents: products are only soft-deleted, so their images stay with them |
| Status columns | Stored as `nvarchar(30)` via EF enum-to-string conversion (readable in SQL, safe to reorder enums) |
| Concurrency | Implemented as a `Version` Guid concurrency token (`IConcurrencyVersioned`, renewed by the save interceptor) so the same model runs on SQL Server and SQLite; `ProductVariants` uses it since CAT-03. Planned on `StockBalances`, `PurchaseOrders`, `Sales`, `CashRegisterSessions`, `ProductVariants` |
| Audit atomicity | `AuditLogs` rows are written by `AuditSaveChangesInterceptor` inside the same transaction as the change (the interceptor opens one when the caller has none). Connection-resiliency retries (`EnableRetryOnFailure`) are therefore not enabled |

## 3. Schema by module

`PK` primary key · `FK` foreign key · `UQ` unique · `IX` index · `CK` check constraint. Audit/soft-delete columns from §2 are implied and not repeated.

### 3.1 Identity, people and access

**AspNetUsers** (`ApplicationUser : IdentityUser`)
- `FullName`, `IsActive` (bool), `LastLoginAt`
- `EmployeeId` FK → Employees, nullable, **UQ filtered**
- `SupplierId` FK → Suppliers, nullable
- `CK`: `NOT (EmployeeId IS NOT NULL AND SupplierId IS NOT NULL)` — a login belongs to staff **or** a supplier, never both
- Standard `AspNetRoles`, `AspNetUserRoles`, `AspNetUserClaims`, `AspNetUserLogins`, `AspNetUserTokens`, `AspNetRoleClaims`

**Employees** — `Id`, `EmployeeCode` (UQ), `FullName`, `Phone`, `Email`, `Address`, `Designation`, `JoiningDate` (date), `EmploymentStatus` (Active, OnLeave, Resigned, Terminated), `NationalId` (nullable)

**Customers** — `Id`, `CustomerCode` (UQ), `FullName`, `Phone` (UQ filtered, nullable), `Email`, `Address`, `CreditLimit` decimal(18,2) default 0, `IsActive`
- Walk-in sales use `CustomerId = NULL`; walk-in customers can never carry a due balance.

**Suppliers** — `Id`, `SupplierCode` (UQ), `SupplierName`, `CompanyName`, `ContactPerson`, `Phone`, `Email`, `Address`, `PaymentTermsDays` (int), `IsActive`

### 3.2 Catalog

| Table | Columns | Keys / constraints |
|---|---|---|
| **ItemGroups** | `Id`, `Name`, `Description`, `SortOrder` | UQ `Name` |
| **Categories** | `Id`, `ItemGroupId`, `Name`, `SizeGroup` (which sizes apply), `Description` | FK ItemGroups; UQ `(ItemGroupId, Name)` |
| **Brands** | `Id`, `Name`, `IsActive` | UQ `Name` |
| **Sizes** | `Id`, `Name` (S, M, 32 …), `SizeGroup`, `SortOrder` | UQ `(SizeGroup, Name)` |
| **Colors** | `Id`, `Name`, `HexCode` (nullable, for swatches) | UQ `Name` |
| **Products** | `Id`, `CategoryId`, `BrandId` (nullable), `Name`, `StyleCode` (UQ), `Description`, `Gender` (Men, Women, Kids, Unisex), `DefaultSellingPrice`, `IsActive` | FK Categories, Brands; IX `Name` |
| **ProductVariants** | `Id`, `ProductId`, `SizeId`, `ColorId`, `Sku`, `Barcode` (nullable), `SellingPrice`, `AverageCost` (18,4), `ReorderLevel` (int), `IsActive`, `Version` | FK Products/Sizes/Colors; **UQ `Sku`** (incl. removed rows); **UQ `Barcode` filtered `WHERE Barcode IS NOT NULL`**; **UQ `(ProductId, SizeId, ColorId)`**; CK `SellingPrice >= 0` |
| **ProductImages** | `Id`, `ProductId`, `ColorId` (nullable), `FilePath` (storage key, unique), `IsPrimary`, `SortOrder`, audit columns | FK Products and Colors (no action); index (ProductId, SortOrder). Not a business record: removing a photo deletes the row and its file |

SKU format (generated, editable): `{StyleCode}-{ColorCode}-{SizeName}`, e.g. `TSH-0012-NVY-M`. Barcodes may be the supplier's EAN-13 or an internally generated Code 128 value.

> SKU and barcode uniqueness also applies to soft-deleted variants (the unique index is **not** filtered) so a scanned barcode can never resolve to two items in history.

### 3.3 Inventory

| Table | Columns | Keys / constraints |
|---|---|---|
| **Warehouses** | `Id`, `Code` (UQ), `Name`, `Location`, `IsSellable` (POS can sell from it), `IsDefault`, `IsActive` | One `IsDefault` (filtered UQ) |
| **StockBalances** | `Id`, `VariantId`, `WarehouseId`, `QuantityOnHand` (int), `LastMovementAt` (null until the first movement). No version column: it is only ever changed by atomic conditional `UPDATE`s | **UQ `(VariantId, WarehouseId)`**; **CK `QuantityOnHand >= 0`** |
| **StockTransactions** | `Id` (bigint), `VariantId`, `WarehouseId`, `TransactionType`, `QuantityChange` (signed int, ≠ 0), `BalanceAfter`, `UnitCost` (18,4), `SourceType`, `SourceId`, `SourceLineId`, `Notes`, `OccurredAt`, `CreatedById` | IX `(VariantId, WarehouseId, OccurredAt)`; IX `(SourceType, SourceId)`; CK `QuantityChange <> 0`; **append-only** (`IAppendOnly`: the save interceptor refuses updates and deletes) |
| **StockAdjustments** | `Id`, `AdjustmentNumber` (UQ), `WarehouseId`, `Reason` (Damage, LossOrTheft, CountCorrection, Found, Other), `Status` (PendingApproval, Approved, Rejected), `Notes`, `RejectionReasonId` (hold damaged goods in Rejections), `RequestedAt/ById`, `ApprovedAt/ById`, `RejectedAt/ById`, `RejectionNote`, `Version` *(INV-05)* | CK rejected ⇒ `RejectedAt` and `RejectionNote`; IX `(Status, RequestedAt)` |
| **StockAdjustmentLines** | `Id`, `StockAdjustmentId`, `VariantId`, `QuantityChange` (signed), `UnitCost` (18,4; average cost when approved) | CK `QuantityChange <> 0`; UQ `(StockAdjustmentId, VariantId)` |
| **StockTransfers** | `Id`, `TransferNumber` (UQ, `TRF-`), `FromWarehouseId`, `ToWarehouseId`, `Status` (Completed; posted on save), `Notes`, `CompletedAt/ById`, `ReversesTransferId` *(INV-06)* | CK From ≠ To; IX `CompletedAt`, `ReversesTransferId` |
| **StockTransferLines** | `Id`, `StockTransferId`, `VariantId`, `Quantity`, `UnitCost` (18,4; average cost when moved) | CK `Quantity > 0`; UQ `(StockTransferId, VariantId)` |
| **RejectionReasons** | `Id`, `Name`, `IsActive` | UQ `Name` |
| **RejectionResolutions** *(INV-04)* | `Id`, `RejectionId`, `Disposition` (not Pending), `Quantity`, `UnitCost` (average cost when resolved), `Notes`, `ResolvedAt`, `ResolvedById` — added only | CK `Quantity > 0`; IX `(Disposition, ResolvedAt)` |
| **Rejections** | `Id`, `VariantId`, `WarehouseId` (where the goods are held), `SourceType` (GoodsReceipt, SalesReturn, StockAdjustment), `SourceId`, `SourceLineId`, `Quantity`, `RejectionReasonId`, `Notes`, `Disposition` (Pending, ReturnToSupplier, Scrapped, RepairedAndRestocked), `QuantityResolved`, `EvidenceFilePath`, `RejectedAt`, `CreatedById` | CK `Quantity > 0`; CK `QuantityResolved BETWEEN 0 AND Quantity`; IX `(Disposition)` |

`TransactionType` values: `OpeningBalance`, `GoodsReceipt`, `Sale`, `SaleCancellation`, `SalesReturn`, `PurchaseReturn`, `AdjustmentIn`, `AdjustmentOut`, `TransferIn`, `TransferOut`, `RejectionRestock`.

Rejected goods are **never** part of `StockBalances`; they live only in `Rejections` until resolved.

### 3.4 Purchasing

| Table | Columns | Keys / constraints |
|---|---|---|
| **PurchaseOrders** | `Id`, `PoNumber` (UQ), `SupplierId`, `WarehouseId` (deliver to), `OrderDate`, `ExpectedDeliveryDate`, `Status`, `Subtotal`, `TotalAmount`, `Notes`, `SubmittedAt`, `ApprovedById`, `ApprovedAt`, `ApprovalNote`, `SupplierRespondedAt`, `SupplierRejectionReason`, `RowVersion` | FK Suppliers, Warehouses; IX `(SupplierId, Status)`; IX `(Status, ExpectedDeliveryDate)` |
| **PurchaseOrderLines** | `Id`, `PurchaseOrderId`, `VariantId`, `QuantityOrdered`, `UnitCost`, `QuantityReceived` (accepted + rejected, maintained by receiving), `QuantityAccepted` | UQ `(PurchaseOrderId, VariantId)`; CK `QuantityOrdered > 0`; CK `QuantityReceived <= QuantityOrdered` (over-delivery is refused; see workflows) |
| **SupplierShipments** | `Id`, `PurchaseOrderId`, `ShipmentReference`, `Carrier`, `DispatchedAt`, `ExpectedArrivalDate`, `Status` (Dispatched, InTransit, Delivered, Cancelled), `Notes`, `SubmittedByUserId` | FK PurchaseOrders |
| **GoodsReceipts** | `Id`, `GrnNumber` (UQ), `PurchaseOrderId`, `SupplierId` (denormalised for supplier filtering), `WarehouseId`, `SupplierInvoiceNumber`, `ReceivedAt` (UTC, = posting time), `ReceivedOn` (Dhaka business date), `AcceptedTotal` (amount payable), `ReceivedById`, `Notes`. `PaidAmount` (cache of posted allocations, kept by `PaymentService`), `Version` (concurrency token: two payments can't both settle the same receipt). v1 posts on save, so there is no `Status`/`PostedAt`; `SupplierShipmentId` arrives with PUR-03 | IX `(SupplierId, ReceivedAt)`; UQ `(SupplierId, SupplierInvoiceNumber)` filtered not null |
| **GoodsReceiptLines** | `Id`, `GoodsReceiptId`, `PurchaseOrderLineId`, `VariantId`, `QuantityReceived`, `QuantityAccepted`, `QuantityRejected`, `RejectionReasonId`, `UnitCost`, `InspectionNotes` | **CK `QuantityAccepted + QuantityRejected = QuantityReceived`**; CK all ≥ 0 |
| **PurchaseReturns** | `Id`, `ReturnNumber` (UQ), `GoodsReceiptId`, `SupplierId`, `WarehouseId`, `Reason`, `Status` (PendingApproval, Approved, Rejected, Dispatched), `CreditAmount` (Σ in-stock lines × GRN cost), `RequestedAt/ById`, `ApprovedAt/ById`, `RejectedAt/ById`, `RejectionReason`, `DispatchedAt/ById`, `DispatchReference`, `Version` *(RET-02)* | CK `CreditAmount ≥ 0`; CK rejected ⇒ reason; IX `GoodsReceiptId`; IX `(SupplierId, Status)`. `GoodsReceipts.ReturnedAmount` caches approved credits (owed = AcceptedTotal − ReturnedAmount − PaidAmount) |
| **PurchaseReturnLines** | `Id`, `PurchaseReturnId`, `GoodsReceiptLineId`, `VariantId`, `Quantity`, `UnitCost`, `RejectionId` (nullable — set when returning already-rejected goods) | CK `Quantity > 0` |

`PurchaseOrderStatus`: `Draft → PendingApproval → Approved | Rejected`; `Approved → SupplierConfirmed | SupplierRejected`; `SupplierConfirmed → PartiallyReceived → Received`; any open state → `Cancelled` (manager); `Received → Closed`. `Approved` is the point at which the supplier can see the order.

### 3.5 Sales and POS

| Table | Columns | Keys / constraints |
|---|---|---|
| **Sales** | `Id`, `InvoiceNumber` (UQ), `CustomerId` (nullable = walk-in), `SalespersonId` (FK Employees), `CashRegisterSessionId`, `WarehouseId`, `SaleAt`, `BusinessDate` (date, Dhaka), `Subtotal`, `LineDiscountTotal`, `InvoiceDiscount`, `TaxTotal`, `GrandTotal`, `PaidAmount`, `DueAmount`, `ChangeGiven` (cash handed back; the cash payment records only the cash kept), `Status` (Completed, Cancelled), `DiscountApprovedById`, `CancelledById`, `CancelledAt`, `CancellationReason`, `Notes`, `RowVersion` | IX `(BusinessDate, Status)` incl. `GrandTotal`; IX `(SalespersonId, BusinessDate)`; IX `(CustomerId, DueAmount)` filtered `DueAmount > 0`; CK `DueAmount >= 0`; CK `PaidAmount >= 0`; CK `ChangeGiven >= 0` |
| **SaleLines** | `Id`, `SaleId`, `VariantId`, `Quantity`, `UnitPrice` (list price at sale), `LineDiscount`, `InvoiceDiscountShare` (prorated), `TaxAmount`, `LineTotal`, `NetUnitPrice` (refund basis), `UnitCost` (avg cost snapshot), `QuantityReturned` | CK `Quantity > 0`; CK `QuantityReturned BETWEEN 0 AND Quantity`; IX `VariantId` |
| **SalesReturns** | `Id`, `ReturnNumber` (UQ), `SaleId`, `CustomerId`, `WarehouseId`, `ReturnAt`, `BusinessDate`, `Reason`, `Status` (PendingApproval, Completed, Rejected), `RefundTotal`, `DueReduced`, `MoneyRefund`, `RefundPaid` (cache), `RefundPaymentMethodId`, `RefundReference`, `ProcessedById`, `ApprovedById`, `ApprovedAt`, `RejectedById`, `RejectedAt`, `RejectionReason`, `Version` *(RET-01: the refund reduces the due first, the rest is paid back; replaces the single RefundMethod column)* | IX `SaleId`; IX `(Status, ReturnAt)`; CK amounts ≥ 0; CK rejected needs reason |
| **SalesReturnLines** | `Id`, `SalesReturnId`, `SaleLineId`, `VariantId`, `Quantity`, `Condition` (Resellable, Damaged), `RefundAmount`, `UnitCost`, `RejectionReasonId` (if damaged) | CK `Quantity > 0`; CK damaged needs a reason |

`PaidAmount` and `DueAmount` on `Sales` are **maintained caches**: `PaidAmount` = Σ inbound allocations to the sale − Σ outbound allocations (refunds of a cancelled sale, POS-06; a cancelled sale's `DueAmount` is 0), `DueAmount` = max(0, `GrandTotal` − `PaidAmount` − returns applied as `ReduceDue`); the source of truth is `PaymentAllocations`. A nightly/manual consistency check (and a unit test) compares them.

### 3.6 Finance

| Table | Columns | Keys / constraints |
|---|---|---|
| **PaymentMethods** | `Id`, `Name`, `Code`, `IsCash`, `RequiresReference` (card slip / MFS TrxID), `IsActive`, `SortOrder` | UQ `Code` |
| **Payments** | `Id`, `PaymentNumber` (UQ), `Direction` (Inbound, Outbound), `PaymentMethodId`, `Amount`, `PaidAt`, `TransactionReference`, `CustomerId` (nullable), `SupplierId` (nullable), `CashRegisterSessionId` (nullable), `Notes`, `Status` (Posted, Voided), `VoidedById`, `VoidedAt`, `VoidReason`, `ReceivedOrPaidById` | CK `Amount > 0`; CK `NOT (CustomerId IS NOT NULL AND SupplierId IS NOT NULL)`; IX `(SupplierId, PaidAt)`; IX `(CustomerId, PaidAt)`; IX `(CashRegisterSessionId)` |
| **PaymentAllocations** | `Id`, `PaymentId`, `SaleId`, `SalesReturnId`, `GoodsReceiptId`, `PurchaseReturnId` (all nullable), `Amount` | **CK exactly one target FK is not null**; CK `Amount > 0`. *FIN-01 status:* only `GoodsReceiptId` exists; each later target adds its column and joins the CK. Allocations add up to their payment; each ≤ the document's outstanding. Payments also carry `BusinessDate`, `Version`; a transaction reference is used once per method among posted payments |
| **ExpenseCategories** | `Id`, `Name`, `IsActive` | UQ `Name` |
| **Expenses** | `Id`, `ExpenseNumber` (UQ), `ExpenseCategoryId`, `Amount`, `ExpenseDate`, `Description`, `PaymentMethodId`, `Reference`, `CashRegisterSessionId` (if paid from drawer), `Status` (Posted, Voided), `RecordedAt/ById`, `VoidedAt/ById`, `VoidReason`, `Version` *(FIN-04)* | CK `Amount > 0`; CK voided ⇒ `VoidedAt` and `VoidReason`; IX `(ExpenseDate, Status)`, `ExpenseCategoryId`, `CashRegisterSessionId` |
| **CashRegisters** | `Id`, `Name` (Counter 1), `WarehouseId`, `IsActive` | UQ `Name` |
| **CashRegisterSessions** | `Id`, `CashRegisterId`, `OpenedById` (FK Employees), `OpenedAt`, `OpeningFloat`, `ClosedAt`, `ClosedById`, `ExpectedCash`, `CountedCash`, `Variance`, `Status` (Open, Closed), `Notes`, `RowVersion` | **UQ `CashRegisterId` filtered `WHERE Status = 'Open'`** (one open shift per register); **UQ `OpenedById` filtered Open** (one open shift per employee) |

Derived balances (computed by query, never stored as editable numbers):
- **Customer due** = Σ `Sales.GrandTotal` (Completed) − Σ inbound allocations to those sales − Σ return amounts applied as `ReduceDue`.
- **Supplier payable** = Σ `GoodsReceipts.AcceptedTotal` (Posted) − Σ approved `PurchaseReturns.TotalAmount` − Σ outbound allocations to receipts + Σ inbound allocations (supplier refunds).
- **Expected cash** for a session = `OpeningFloat` + cash inbound − cash outbound − cash expenses.

### 3.7 System

| Table | Columns |
|---|---|
| **Settings** | `Key` (PK, nvarchar 100), `Value`, `UpdatedAt`, `UpdatedById` — keys read by `AppSettings` (e.g. `Sales.VatRatePercent`, `Sales.MaxDiscountPercent`, `Sales.RegisterVarianceThreshold`, invoice header `Shop.Name`/`Shop.Address`/`Shop.Phone`/`Shop.VatRegistration`, `Sales.InvoiceFooter`) |
| **DocumentSequences** | `Id`, `DocumentType`, `Year`, `Prefix`, `NextNumber`; UQ `(DocumentType, Year)` |
| **AuditLogs** | `Id` (bigint), `UserId`, `UserName`, `Action` (Create, Update, SoftDelete, Approve, Cancel, Void, Login …), `EntityName`, `EntityId`, `OldValues` (json), `NewValues` (json), `IpAddress`, `CorrelationId`, `CreatedAt`; IX `(EntityName, EntityId)`, IX `(CreatedAt)` |
| **UserActivityLogs** | `Id` (bigint), `UserId`, `Activity` (LoginSucceeded, LoginFailed, LockedOut, Logout, PasswordReset), `IpAddress`, `UserAgent`, `CreatedAt` |
| **Notifications** | `Id`, `UserId` (required), `Role` (audience it was sent to, informational), `Title`, `Message`, `Link`, `Severity`, `IsRead`, `ReadAt`, `CreatedAt`; IX `(UserId, IsRead, CreatedAt)`. Messages to a role are expanded to one row per active user when sent (implemented PUR-02), so each person has their own read state |
| **AIQueryLogs** | `Id`, `UserId`, `Question`, `ToolsInvoked` (json), `Response`, `TokensUsed`, `CreatedAt` |

## 4. Relationship overview

```mermaid
erDiagram
    ItemGroups ||--o{ Categories : contains
    Categories ||--o{ Products : contains
    Brands ||--o{ Products : brands
    Products ||--o{ ProductVariants : "has size/colour"
    Sizes ||--o{ ProductVariants : ""
    Colors ||--o{ ProductVariants : ""
    ProductVariants ||--o{ StockBalances : "per warehouse"
    Warehouses ||--o{ StockBalances : ""
    ProductVariants ||--o{ StockTransactions : ledger
    Suppliers ||--o{ PurchaseOrders : receives
    PurchaseOrders ||--o{ PurchaseOrderLines : ""
    PurchaseOrders ||--o{ SupplierShipments : ""
    PurchaseOrders ||--o{ GoodsReceipts : "partial deliveries"
    GoodsReceipts ||--o{ GoodsReceiptLines : ""
    PurchaseOrderLines ||--o{ GoodsReceiptLines : ""
    GoodsReceipts ||--o{ PurchaseReturns : ""
    GoodsReceiptLines ||--o{ PurchaseReturnLines : ""
    Customers |o--o{ Sales : ""
    Employees ||--o{ Sales : sells
    CashRegisterSessions ||--o{ Sales : ""
    Sales ||--o{ SaleLines : ""
    Sales ||--o{ SalesReturns : ""
    SaleLines ||--o{ SalesReturnLines : ""
    Payments ||--o{ PaymentAllocations : "split across"
    PaymentAllocations }o--o| Sales : settles
    PaymentAllocations }o--o| GoodsReceipts : settles
    CashRegisters ||--o{ CashRegisterSessions : shifts
    Employees |o--o| AspNetUsers : "staff login"
    Suppliers ||--o{ AspNetUsers : "portal logins"
```

## 5. Stock concurrency and integrity

The only code that changes stock is `StockService`. It is always called inside the caller's database transaction.

**Decrease (sale, purchase return, adjustment out, transfer out)**

```csharp
var rows = await db.StockBalances
    .Where(s => s.VariantId == variantId && s.WarehouseId == warehouseId
             && s.QuantityOnHand >= qty)
    .ExecuteUpdateAsync(s => s
        .SetProperty(b => b.QuantityOnHand, b => b.QuantityOnHand - qty)
        .SetProperty(b => b.LastMovementAt, now));
if (rows == 0) return Result.Fail(StockErrors.Insufficient(variantId, qty));
// then insert StockTransaction with BalanceAfter read back under the same transaction
```

This is a single atomic `UPDATE … WHERE QuantityOnHand >= @qty`. Two cashiers selling the last shirt cannot both succeed: SQL Server serialises the row update, and the loser gets 0 rows affected. `CK QuantityOnHand >= 0` is the last line of defence.

**Increase (receipt, return, adjustment in)** — `MERGE`-style upsert via "update, and insert if 0 rows" with a unique index on `(VariantId, WarehouseId)` catching races.

**Lock ordering** — multi-line operations process lines ordered by `VariantId` to avoid deadlocks between concurrent sales.

**Average cost** — on posting a goods receipt: `newAvg = (onHandAllWarehouses × oldAvg + acceptedQty × unitCost) / (onHandAllWarehouses + acceptedQty)`, updated on `ProductVariants` with its `RowVersion`.

**Document numbers** — `DocumentNumberGenerator` increments the year's `DocumentSequences` row with one atomic `ExecuteUpdate` (`NextNumber = NextNumber + 1`), which holds the row lock until the surrounding transaction ends, then reads the value back in the same transaction. A rolled-back document therefore releases its number, and parallel tills never share one (integration test: 25 parallel requests on SQL Server). The year's row is created on first use with a parameterised `INSERT … WHERE NOT EXISTS` that bypasses the change tracker, so the caller's pending changes are never saved early.

**Implementation (INV-01)** — `StockService.IncreaseAsync` / `DecreaseAsync` take a `StockMovement` (positive quantity, type, source document) and must run inside the caller's transaction (they throw otherwise). The empty balance row for a first receipt is created by `IStockBalanceRows` (Infrastructure, `INSERT … WHERE NOT EXISTS`). An architecture test fails if any other source file writes the stock tables. Products and variants with stock history can't be removed, only deactivated.

**Ledger reconciliation** — `StockService.FindMismatchesAsync` (tests now; the admin health check in SYS-03) asserts `StockBalances.QuantityOnHand = Σ StockTransactions.QuantityChange` per variant/warehouse.

## 6. Index plan (beyond keys and uniques)

| Query | Index |
|---|---|
| POS search by name / SKU / barcode | `ProductVariants(Sku)`, `ProductVariants(Barcode)`, `Products(Name)`; search uses `StartsWith` (sargable) on SKU/barcode, `Contains` on name limited to 20 results |
| Today's sales, monthly totals | `Sales(BusinessDate, Status) INCLUDE (GrandTotal, PaidAmount, DueAmount, SalespersonId)` |
| Top-selling products | `SaleLines(VariantId) INCLUDE (Quantity, LineTotal, UnitCost)` |
| Low stock | `StockBalances(WarehouseId, QuantityOnHand)` joined to `ProductVariants.ReorderLevel` |
| Stock movement history | `StockTransactions(VariantId, WarehouseId, OccurredAt)` |
| Supplier portal lists | `PurchaseOrders(SupplierId, Status)`, `GoodsReceipts(SupplierId, ReceivedAt)`, `Payments(SupplierId, PaidAt)` |
| Customer dues | filtered `Sales(CustomerId) WHERE DueAmount > 0` |
| Audit search | `AuditLogs(EntityName, EntityId)`, `AuditLogs(CreatedAt)` |

**Added in QA-04** (migration `AddReportingIndexes`): the review found date columns that reports and list pages filter or sort on with no index leading on them. It adds single-column indexes on:
- `Payments.BusinessDate`;
- `StockTransactions.OccurredAt`;
- `GoodsReceipts.ReceivedAt` and `ReceivedOn`;
- `PurchaseOrders.OrderDate`;
- `SalesReturns.ApprovedAt`;
- `PurchaseReturns.ApprovedAt`;
- `StockAdjustments.ApprovedAt`;
- `CashRegisterSessions.ClosedAt`;
- `Sales.CancelledAt`.

Existing composite indexes already cover the per-item, per-supplier and per-customer lookups.

## 7. Seed data (development only, idempotent)

Seeders check by natural key (role name, email, SKU, code) before inserting, so they are safe to run repeatedly.

- Roles: Admin, Manager, SalesEmployee, InventoryOfficer, Supplier
- Users: 1 admin, 1 manager, 2 sales employees, 1 inventory officer, 2 supplier users (each linked to a different supplier). Passwords come from `appsettings.Development.json`/User Secrets and are documented in README as **development-only**
- Lookups: item groups (Menswear, Womenswear, Kidswear, Accessories), categories (Shirts, T-Shirts, Polo, Trousers, Jeans, Panjabi, Kurti, Saree …), sizes (XS–XXL, waist 28–40, kids ages), colours, brands, payment methods (Cash, Card, bKash, Nagad, Bank Transfer), expense categories, rejection reasons
- Two warehouses, two cash registers
- ~25 products → ~200 variants with opening stock posted **through `StockService`** (as `OpeningBalance` transactions, so the ledger reconciles)
- Sample customers, POs in several statuses, posted goods receipts, completed sales with full and partial payments, one sales return

## 8. Migration policy

- One migration per feature PR, named for the feature (`AddPurchasing`), reviewed in the diff.
- No destructive changes (drop column/table, type narrowing) without a written impact note in the PR.
- `dotnet ef migrations script --idempotent` produces the deployable script for production.
