using GarmentsPOS.Domain.Purchasing;

namespace GarmentsPOS.Application.Features.SupplierPortal;

/// <summary>How an order looks to the supplier: fewer states than staff see.</summary>
public enum SupplierOrderStage
{
    AwaitingYourConfirmation,
    Confirmed,
    Declined,
    PartlyDelivered,
    Delivered,
    Closed,
    Cancelled,
}

/// <summary>The supplier's order list filter. <see cref="From"/>/<see cref="To"/> are order dates (inclusive); either may be left out.</summary>
public sealed record SupplierOrderQuery(string? Search = null, SupplierOrderStage? Stage = null, int? Page = null, int? PageSize = null,
    DateOnly? From = null, DateOnly? To = null);

public sealed record SupplierOrderRow(
    int Id,
    string PoNumber,
    DateOnly OrderDate,
    DateOnly? ExpectedDeliveryDate,
    string DeliverTo,
    SupplierOrderStage Stage,
    int Units,
    int UnitsReceived,
    decimal TotalAmount);

public sealed record SupplierOrderLine(
    string Sku,
    string? Barcode,
    string ProductName,
    string ColorName,
    string SizeName,
    int QuantityOrdered,
    decimal UnitCost,
    decimal LineTotal,
    int QuantityReceived);

/// <summary>
/// An order as the supplier sees it: no internal notes, approver names, average costs or other suppliers' data.
/// Cancellation and close reasons are shown because the supplier was already told them.
/// </summary>
public sealed record SupplierOrderDetails(
    int Id,
    string PoNumber,
    DateOnly OrderDate,
    DateOnly? ExpectedDeliveryDate,
    string DeliverTo,
    string? DeliverToLocation,
    SupplierOrderStage Stage,
    decimal TotalAmount,
    DateTime? ApprovedAtLocal,
    string? CancellationReason,
    string? CloseReason,
    IReadOnlyList<SupplierOrderLine> Lines)
{
    /// <summary>When the supplier confirmed or declined the order in the portal.</summary>
    public DateTime? RespondedAtLocal { get; init; }

    /// <summary>The supplier's own reason for declining.</summary>
    public string? DeclineReason { get; init; }

    /// <summary>Posted back with an answer so a change made by the shop in between is noticed.</summary>
    public Guid Version { get; init; }

    public bool CanRespond => Stage == SupplierOrderStage.AwaitingYourConfirmation;

    public int Units => Lines.Sum(l => l.QuantityOrdered);

    public int UnitsReceived => Lines.Sum(l => l.QuantityReceived);
}

public sealed record SupplierPortalSummary(
    int AwaitingConfirmation,
    int OpenOrders,
    decimal OpenOrdersValue,
    int UnitsToDeliver,
    IReadOnlyList<SupplierOrderRow> Recent);

public static class SupplierOrderStages
{
    public static SupplierOrderStage From(PurchaseOrderStatus status) => status switch
    {
        PurchaseOrderStatus.Approved => SupplierOrderStage.AwaitingYourConfirmation,
        PurchaseOrderStatus.SupplierConfirmed => SupplierOrderStage.Confirmed,
        PurchaseOrderStatus.SupplierRejected => SupplierOrderStage.Declined,
        PurchaseOrderStatus.PartiallyReceived => SupplierOrderStage.PartlyDelivered,
        PurchaseOrderStatus.Received => SupplierOrderStage.Delivered,
        PurchaseOrderStatus.Closed => SupplierOrderStage.Closed,
        PurchaseOrderStatus.Cancelled => SupplierOrderStage.Cancelled,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Suppliers never see orders in this state."),
    };

    public static IReadOnlyList<PurchaseOrderStatus> Statuses(SupplierOrderStage stage) => stage switch
    {
        SupplierOrderStage.AwaitingYourConfirmation => [PurchaseOrderStatus.Approved],
        SupplierOrderStage.Confirmed => [PurchaseOrderStatus.SupplierConfirmed],
        SupplierOrderStage.Declined => [PurchaseOrderStatus.SupplierRejected],
        SupplierOrderStage.PartlyDelivered => [PurchaseOrderStatus.PartiallyReceived],
        SupplierOrderStage.Delivered => [PurchaseOrderStatus.Received],
        SupplierOrderStage.Closed => [PurchaseOrderStatus.Closed],
        SupplierOrderStage.Cancelled => [PurchaseOrderStatus.Cancelled],
        _ => [],
    };
}
