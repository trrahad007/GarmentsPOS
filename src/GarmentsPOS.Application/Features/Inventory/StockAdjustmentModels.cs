using GarmentsPOS.Domain.Inventory;

namespace GarmentsPOS.Application.Features.Inventory;

/// <summary>One requested line: an item by SKU or barcode, and the signed change (+ adds, − takes out).</summary>
public sealed record StockAdjustmentLineRequest(string? Code, int QuantityChange);

public sealed record StockAdjustmentRequest(
    int WarehouseId,
    StockAdjustmentReason Reason,
    string? Notes,
    IReadOnlyList<StockAdjustmentLineRequest> Lines,
    int? RejectionReasonId = null);

public sealed record AdjustmentOption(int Id, string Name);

public sealed record StockAdjustmentForm(IReadOnlyList<AdjustmentOption> Warehouses, IReadOnlyList<AdjustmentOption> RejectionReasons, int DefaultWarehouseId);

public sealed record StockAdjustmentQuery(StockAdjustmentStatus? Status = null, int? Page = null, int? PageSize = null);

public sealed record StockAdjustmentRow(
    int Id,
    string AdjustmentNumber,
    DateTime RequestedAtLocal,
    string Warehouse,
    StockAdjustmentReason Reason,
    int UnitsIn,
    int UnitsOut,
    StockAdjustmentStatus Status);

public sealed record StockAdjustmentLineView(int VariantId, string Sku, string ProductName, string ColorName, string SizeName, int QuantityChange, decimal? UnitCost, int OnHandNow)
{
    public decimal? Value => UnitCost is { } cost ? decimal.Round(QuantityChange * cost, 2, MidpointRounding.AwayFromZero) : null;
}

public sealed record StockAdjustmentDetails(
    int Id,
    string AdjustmentNumber,
    DateTime RequestedAtLocal,
    int WarehouseId,
    string Warehouse,
    StockAdjustmentReason Reason,
    string Notes,
    string? RejectionReason,
    StockAdjustmentStatus Status,
    string? RequestedBy,
    string? ApprovedBy,
    DateTime? ApprovedAtLocal,
    string? RejectedBy,
    string? RejectionNote,
    Guid Version,
    bool CanDecide,
    bool IsOwnRequest,
    IReadOnlyList<StockAdjustmentLineView> Lines)
{
    public decimal? NetValue => Status == StockAdjustmentStatus.Approved ? Lines.Sum(l => l.Value ?? 0m) : null;
}

public static class StockAdjustmentErrors
{
    public const string Forbidden = "adjustment.forbidden";
    public const string NotFound = "adjustment.not_found";
    public const string SelfApproval = "adjustment.self_approval";
    public const string Insufficient = "adjustment.insufficient";
}
