namespace GarmentsPOS.Application.Features.Inventory;

/// <summary>One requested line: an item by SKU or barcode and how many to move.</summary>
public sealed record StockTransferLineRequest(string? Code, int Quantity);

public sealed record StockTransferRequest(int FromWarehouseId, int ToWarehouseId, IReadOnlyList<StockTransferLineRequest> Lines, string? Notes = null);

public sealed record StockTransferForm(IReadOnlyList<AdjustmentOption> Warehouses, int DefaultFromId, int DefaultToId);

public sealed record StockTransferQuery(int? WarehouseId = null, int? Page = null, int? PageSize = null);

public sealed record StockTransferRow(int Id, string TransferNumber, DateTime CompletedAtLocal, string FromWarehouse, string ToWarehouse, int Units, bool IsReversal);

public sealed record StockTransferLineView(string Sku, string ProductName, string ColorName, string SizeName, int Quantity, decimal UnitCost, int FromOnHand, int ToOnHand)
{
    public decimal Value => decimal.Round(Quantity * UnitCost, 2, MidpointRounding.AwayFromZero);
}

public sealed record StockTransferDetails(
    int Id,
    string TransferNumber,
    DateTime CompletedAtLocal,
    string? CompletedBy,
    int FromWarehouseId,
    string FromWarehouse,
    int ToWarehouseId,
    string ToWarehouse,
    string? Notes,
    int? ReversesTransferId,
    string? ReversesNumber,
    int? ReversedById,
    string? ReversedByNumber,
    bool CanReverse,
    IReadOnlyList<StockTransferLineView> Lines)
{
    public int Units => Lines.Sum(l => l.Quantity);

    public decimal Value => Lines.Sum(l => l.Value);
}

public static class StockTransferErrors
{
    public const string Forbidden = "transfer.forbidden";
    public const string NotFound = "transfer.not_found";
    public const string Insufficient = "transfer.insufficient";
}
