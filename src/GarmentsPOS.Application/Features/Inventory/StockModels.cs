using GarmentsPOS.Domain.Inventory;

namespace GarmentsPOS.Application.Features.Inventory;

/// <summary>A request to move <see cref="Quantity"/> units (always positive) of one variant in one warehouse.</summary>
public sealed record StockMovement(
    int VariantId,
    int WarehouseId,
    int Quantity,
    StockTransactionType Type,
    StockSourceType SourceType,
    int? SourceId = null,
    int? SourceLineId = null,
    decimal? UnitCost = null,
    string? Notes = null);

public sealed record StockMovementResult(long TransactionId, int BalanceAfter);

/// <summary>A variant/warehouse whose balance doesn't equal the sum of its ledger rows.</summary>
public sealed record StockMismatch(int VariantId, int WarehouseId, int QuantityOnHand, int LedgerTotal);

public static class StockErrors
{
    public const string Insufficient = "stock.insufficient";
    public const string Warehouse = "stock.warehouse";
    public const string Variant = "stock.variant";
}
