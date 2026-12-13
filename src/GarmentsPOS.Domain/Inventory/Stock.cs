using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Common;

namespace GarmentsPOS.Domain.Inventory;

/// <summary>Why stock moved. Each type moves stock in one direction only (see <see cref="StockTransactionTypes"/>).</summary>
public enum StockTransactionType
{
    OpeningBalance,
    GoodsReceipt,
    Sale,
    SaleCancellation,
    SalesReturn,
    PurchaseReturn,
    AdjustmentIn,
    AdjustmentOut,
    TransferIn,
    TransferOut,
    RejectionRestock,
}

/// <summary>The kind of document that caused a stock movement.</summary>
public enum StockSourceType
{
    OpeningBalance,
    GoodsReceipt,
    Sale,
    SalesReturn,
    PurchaseReturn,
    StockAdjustment,
    StockTransfer,
    Rejection,
}

public static class StockTransactionTypes
{
    public static bool Increases(StockTransactionType type) => type is StockTransactionType.OpeningBalance
        or StockTransactionType.GoodsReceipt
        or StockTransactionType.SaleCancellation
        or StockTransactionType.SalesReturn
        or StockTransactionType.AdjustmentIn
        or StockTransactionType.TransferIn
        or StockTransactionType.RejectionRestock;
}

/// <summary>
/// The current quantity of one variant in one warehouse. Changed only by StockService, with atomic conditional
/// updates; it always equals the sum of that variant's <see cref="StockTransaction"/> rows in that warehouse.
/// </summary>
public sealed class StockBalance : Entity
{
    public int VariantId { get; set; }

    public ProductVariant? Variant { get; set; }

    public int WarehouseId { get; set; }

    public Warehouse? Warehouse { get; set; }

    public int QuantityOnHand { get; set; }

    public DateTime? LastMovementAt { get; set; }
}

/// <summary>One stock movement. Append-only: never updated or deleted; mistakes are corrected by a new movement.</summary>
public sealed class StockTransaction : IAppendOnly, IFinancialRecord
{
    public const int NotesLength = 500;

    public long Id { get; set; }

    public int VariantId { get; set; }

    public ProductVariant? Variant { get; set; }

    public int WarehouseId { get; set; }

    public Warehouse? Warehouse { get; set; }

    public StockTransactionType TransactionType { get; set; }

    /// <summary>Signed: positive adds stock, negative removes it. Never zero.</summary>
    public int QuantityChange { get; set; }

    /// <summary>Quantity on hand in this warehouse right after the movement.</summary>
    public int BalanceAfter { get; set; }

    public decimal? UnitCost { get; set; }

    public StockSourceType SourceType { get; set; }

    public int? SourceId { get; set; }

    public int? SourceLineId { get; set; }

    public string? Notes { get; set; }

    public DateTime OccurredAt { get; set; }

    public string? CreatedById { get; set; }
}
