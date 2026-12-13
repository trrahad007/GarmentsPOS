namespace GarmentsPOS.Application.Features.Inventory;

public sealed record OpeningStockLine(int VariantId, int Quantity, decimal? UnitCost = null);

public sealed record OpeningStockInput(int WarehouseId, IReadOnlyList<OpeningStockLine> Lines, string? Notes = null);

public sealed record OpeningStockPosted(int Variants, int Units);

public sealed record WarehouseOption(int Id, string Code, string Name, bool IsDefault);

public sealed record OpeningStockRow(
    int VariantId,
    string Sku,
    string ColorName,
    string? ColorHex,
    string SizeName,
    int OnHandHere,
    bool HasHistoryHere,
    bool IsActive,
    decimal AverageCost);

public sealed record OpeningStockSheet(
    int ProductId,
    string ProductName,
    string StyleCode,
    WarehouseOption Warehouse,
    IReadOnlyList<WarehouseOption> Warehouses,
    IReadOnlyList<OpeningStockRow> Rows,
    bool IsOpen);
