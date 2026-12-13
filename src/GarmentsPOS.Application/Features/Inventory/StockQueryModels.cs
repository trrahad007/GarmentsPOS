using GarmentsPOS.Domain.Inventory;

namespace GarmentsPOS.Application.Features.Inventory;

public enum StockLevel
{
    InStock,
    Low,
    Out,
}

public static class StockLevels
{
    /// <summary>Out at zero; low at or below the reorder level; otherwise in stock.</summary>
    public static StockLevel Of(int onHand, int reorderLevel) =>
        onHand <= 0 ? StockLevel.Out : onHand <= reorderLevel ? StockLevel.Low : StockLevel.InStock;
}

public sealed record StockProductQuery(string? Search = null, int? CategoryId = null, int? WarehouseId = null, bool LowOnly = false, int? Page = null, int? PageSize = null);

public sealed record StockProductRow(
    int ProductId,
    string Name,
    string StyleCode,
    string CategoryName,
    bool IsActive,
    int Variants,
    int OnHand,
    int LowCount,
    int OutCount,
    decimal Value);

public sealed record VariantStock(
    int VariantId,
    string Sku,
    int SizeId,
    string SizeName,
    int ColorId,
    string ColorName,
    string? ColorHex,
    int ReorderLevel,
    bool IsActive,
    decimal AverageCost,
    IReadOnlyDictionary<int, int> ByWarehouse)
{
    public int Total => ByWarehouse.Values.Sum();

    public int In(int? warehouseId) => warehouseId is { } id ? ByWarehouse.GetValueOrDefault(id) : Total;
}

public sealed record SizeColumn(int Id, string Name);

public sealed record ColorRow(int Id, string Name, string? Hex);

/// <summary>A product's stock: variants (colour, then size order), sizes in scale order and colours by name, for a size × colour grid.</summary>
public sealed record ProductStock(
    int ProductId,
    string Name,
    string StyleCode,
    string CategoryName,
    IReadOnlyList<WarehouseOption> Warehouses,
    IReadOnlyList<SizeColumn> Sizes,
    IReadOnlyList<ColorRow> Colors,
    IReadOnlyList<VariantStock> Variants)
{
    public VariantStock? Find(int sizeId, int colorId) => Variants.FirstOrDefault(v => v.SizeId == sizeId && v.ColorId == colorId);
}

public sealed record MovementQuery(
    string? Search = null,
    int? WarehouseId = null,
    StockTransactionType? Type = null,
    DateOnly? From = null,
    DateOnly? To = null,
    int? VariantId = null,
    int? Page = null,
    int? PageSize = null);

public sealed record MovementRow(
    long Id,
    DateTime OccurredAtLocal,
    int VariantId,
    int ProductId,
    string ProductName,
    string Sku,
    string WarehouseName,
    StockTransactionType Type,
    int Change,
    int BalanceAfter,
    decimal? UnitCost,
    StockSourceType SourceType,
    int? SourceId,
    string? Notes,
    string? CreatedBy);

public sealed record LowStockQuery(string? Search = null, int? WarehouseId = null, int? Page = null, int? PageSize = null);

public sealed record LowStockRow(
    int VariantId,
    int ProductId,
    string ProductName,
    string Sku,
    string ColorName,
    string SizeName,
    int OnHand,
    int ReorderLevel)
{
    public StockLevel Level => StockLevels.Of(OnHand, ReorderLevel);

    /// <summary>Units needed to get back above the reorder level.</summary>
    public int Shortfall => Math.Max(ReorderLevel - OnHand + 1, 1);
}

public sealed record StockSummary(
    int UnitsOnHand,
    int VariantsInStock,
    int LowCount,
    int OutCount,
    decimal Value,
    IReadOnlyList<MovementRow> RecentMovements,
    IReadOnlyList<LowStockRow> LowStock);
