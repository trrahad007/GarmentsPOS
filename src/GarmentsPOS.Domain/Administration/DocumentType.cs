namespace GarmentsPOS.Domain.Administration;

/// <summary>Documents that receive a sequential, human-readable number such as <c>INV-2026-000123</c>.</summary>
public enum DocumentType
{
    Invoice,
    PurchaseOrder,
    GoodsReceipt,
    SalesReturn,
    PurchaseReturn,
    Payment,
    Expense,
    StockAdjustment,
    StockTransfer,
}
