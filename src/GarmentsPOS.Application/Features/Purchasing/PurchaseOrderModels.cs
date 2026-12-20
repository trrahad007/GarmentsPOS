using GarmentsPOS.Domain.Purchasing;

namespace GarmentsPOS.Application.Features.Purchasing;

/// <summary>List filter. <see cref="From"/> and <see cref="To"/> are order dates (inclusive); either may be left out.</summary>
public sealed record PurchaseOrderQuery(string? Search = null, PurchaseOrderStatus? Status = null, int? SupplierId = null, int? Page = null, int? PageSize = null,
    DateOnly? From = null, DateOnly? To = null);

public sealed record PurchaseOrderRow(
    int Id,
    string PoNumber,
    string SupplierName,
    string WarehouseName,
    DateOnly OrderDate,
    DateOnly? ExpectedDeliveryDate,
    PurchaseOrderStatus Status,
    int Lines,
    int Units,
    decimal TotalAmount);

public sealed record PurchaseOrderLineInput(int VariantId, int Quantity, decimal UnitCost);

public sealed record PurchaseOrderInput
{
    public int? SupplierId { get; init; }

    public int? WarehouseId { get; init; }

    public DateOnly? ExpectedDeliveryDate { get; init; }

    public string? Notes { get; init; }

    /// <summary>Lines with quantity 0 are ignored, so a whole product can be added and only some sizes ordered.</summary>
    public IReadOnlyList<PurchaseOrderLineInput> Lines { get; init; } = [];

    /// <summary>The version that was edited (existing orders only).</summary>
    public Guid Version { get; init; }
}

public sealed record OrderLineView(
    int LineId,
    int VariantId,
    int ProductId,
    string ProductName,
    string Sku,
    string ColorName,
    string SizeName,
    int QuantityOrdered,
    decimal UnitCost,
    decimal LineTotal,
    int QuantityReceived,
    int QuantityAccepted);

public sealed record PurchaseOrderDetails(
    int Id,
    string PoNumber,
    int SupplierId,
    string SupplierName,
    string SupplierCode,
    string? SupplierPhone,
    bool SupplierActive,
    int WarehouseId,
    string WarehouseName,
    DateOnly OrderDate,
    DateOnly? ExpectedDeliveryDate,
    PurchaseOrderStatus Status,
    decimal Subtotal,
    decimal TotalAmount,
    string? Notes,
    string? CreatedBy,
    DateTime CreatedAtLocal,
    string? SubmittedBy,
    DateTime? SubmittedAtLocal,
    string? ApprovalNote,
    string? SupplierRejectionReason,
    Guid Version,
    IReadOnlyList<OrderLineView> Lines)
{
    public int Units => Lines.Sum(l => l.QuantityOrdered);

    public int UnitsReceived => Lines.Sum(l => l.QuantityReceived);

    /// <summary>Decisions taken on the order, oldest first (approved, rejected, cancelled, closed).</summary>
    public IReadOnlyList<OrderEvent> History { get; init; } = [];

    /// <summary>The users who created or submitted the order (for the self-approval rule).</summary>
    public IReadOnlyList<string> RaisedByUserIds { get; init; } = [];
}

public sealed record OrderEvent(string What, DateTime AtLocal, string? By, string? Note);

public sealed record OrderOption(int Id, string Name, string? Detail = null);

public sealed record ProductOption(int Id, string Name, string StyleCode, string CategoryName);

public sealed record PurchaseOrderFormOptions(IReadOnlyList<OrderOption> Suppliers, IReadOnlyList<OrderOption> Warehouses, IReadOnlyList<ProductOption> Products);

/// <summary>A variant offered when adding a product to an order; the suggested cost is its average cost.</summary>
public sealed record OrderableVariant(int VariantId, string Sku, string ProductName, string ColorName, string SizeName, decimal SuggestedCost);

public static class PurchaseOrderLimits
{
    public const int MaxLines = 300;
    public const int MaxQuantity = 100_000;
    public const decimal MaxUnitCost = 9_999_999.9999m;
}
