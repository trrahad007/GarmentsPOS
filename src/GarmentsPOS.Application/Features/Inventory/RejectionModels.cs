using GarmentsPOS.Domain.Inventory;

namespace GarmentsPOS.Application.Features.Inventory;

public enum RejectionFilter
{
    Pending,
    Resolved,
    All,
}

public sealed record RejectionQuery(RejectionFilter Status = RejectionFilter.Pending, RejectionSource? Source = null, string? Search = null, int? Page = null, int? PageSize = null);

public sealed record RejectionRow(
    int Id,
    DateTime RejectedAtLocal,
    string ProductName,
    string Sku,
    string ColorName,
    string SizeName,
    string WarehouseName,
    RejectionSource Source,
    string? SourceNumber,
    string? SupplierName,
    string Reason,
    int Quantity,
    int QuantityResolved,
    RejectionDisposition Disposition)
{
    public int Outstanding => Quantity - QuantityResolved;
}

public sealed record RejectionResolutionView(
    RejectionDisposition Disposition,
    int Quantity,
    decimal UnitCost,
    string? Notes,
    DateTime ResolvedAtLocal,
    string? ResolvedBy)
{
    public decimal Value => Quantity * UnitCost;
}

public sealed record RejectionDetails(
    RejectionRow Rejection,
    int? SourceId,
    string? Notes,
    decimal AverageCost,
    Guid Version,
    bool CanScrap,
    bool CanRestock,
    IReadOnlyList<RejectionResolutionView> Resolutions);

public static class RejectionErrors
{
    public const string NotFound = "rejection.not_found";
    public const string Forbidden = "rejection.forbidden";
}
