using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace GarmentsPOS.Application.Common.Interfaces;

/// <summary>
/// The database as seen by Application services. EF Core already provides the unit of work and
/// repository behaviour, so services query these sets directly (see docs/PROJECT_ARCHITECTURE.md, D3).
/// </summary>
public interface IApplicationDbContext
{
    DbSet<AuditLog> AuditLogs { get; }

    DbSet<Setting> Settings { get; }

    DbSet<UserActivityLog> UserActivityLogs { get; }

    DbSet<DocumentSequence> DocumentSequences { get; }

    DbSet<ItemGroup> ItemGroups { get; }

    DbSet<Category> Categories { get; }

    DbSet<Brand> Brands { get; }

    DbSet<Size> Sizes { get; }

    DbSet<Color> Colors { get; }

    DbSet<Product> Products { get; }

    DbSet<ProductVariant> ProductVariants { get; }

    DbSet<ProductImage> ProductImages { get; }

    DbSet<Warehouse> Warehouses { get; }

    /// <summary>Read-only outside <c>StockService</c>, the only code allowed to change stock.</summary>
    DbSet<StockBalance> StockBalances { get; }

    DbSet<StockTransaction> StockTransactions { get; }

    DbSet<PurchaseOrder> PurchaseOrders { get; }

    DbSet<Notification> Notifications { get; }

    DbSet<PurchaseOrderLine> PurchaseOrderLines { get; }

    DbSet<GoodsReceipt> GoodsReceipts { get; }

    DbSet<GoodsReceiptLine> GoodsReceiptLines { get; }

    DbSet<RejectionReason> RejectionReasons { get; }

    DbSet<Rejection> Rejections { get; }

    DbSet<StockAdjustment> StockAdjustments { get; }

    DbSet<StockAdjustmentLine> StockAdjustmentLines { get; }

    DbSet<StockTransfer> StockTransfers { get; }

    DbSet<HeldSale> HeldSales { get; }

    DbSet<StockTransferLine> StockTransferLines { get; }

    DbSet<RejectionResolution> RejectionResolutions { get; }

    DbSet<PaymentMethod> PaymentMethods { get; }

    DbSet<CashRegister> CashRegisters { get; }

    DbSet<CashRegisterSession> CashRegisterSessions { get; }

    DbSet<Employee> Employees { get; }

    DbSet<Supplier> Suppliers { get; }

    DbSet<Customer> Customers { get; }

    DbSet<Sale> Sales { get; }

    DbSet<SaleLine> SaleLines { get; }

    DbSet<SalesReturn> SalesReturns { get; }

    DbSet<SalesReturnLine> SalesReturnLines { get; }

    DbSet<PurchaseReturn> PurchaseReturns { get; }

    DbSet<PurchaseReturnLine> PurchaseReturnLines { get; }

    DbSet<Payment> Payments { get; }

    DbSet<ExpenseCategory> ExpenseCategories { get; }

    DbSet<Expense> Expenses { get; }

    DbSet<PaymentAllocation> PaymentAllocations { get; }

    /// <summary>Used by services to open a transaction around multi-table stock and money writes.</summary>
    DatabaseFacade Database { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
