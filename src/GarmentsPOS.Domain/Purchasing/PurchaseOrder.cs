using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Common;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.People;

namespace GarmentsPOS.Domain.Purchasing;

/// <summary>Lifecycle of a purchase order (docs/BUSINESS_WORKFLOWS.md §1).</summary>
public enum PurchaseOrderStatus
{
    Draft,
    PendingApproval,
    Approved,
    Rejected,
    SupplierConfirmed,
    SupplierRejected,
    PartiallyReceived,
    Received,
    Closed,
    Cancelled,
}

public static class PurchaseOrderStatuses
{
    /// <summary>Statuses in which the order can still be edited by its creator (a rejected order goes back to draft on edit).</summary>
    public static bool IsEditable(PurchaseOrderStatus status) => status is PurchaseOrderStatus.Draft or PurchaseOrderStatus.Rejected;

    /// <summary>Statuses from which an order can be cancelled, provided nothing has been received.</summary>
    public static bool IsCancellable(PurchaseOrderStatus status) => status is PurchaseOrderStatus.Draft
        or PurchaseOrderStatus.PendingApproval or PurchaseOrderStatus.Rejected or PurchaseOrderStatus.Approved
        or PurchaseOrderStatus.SupplierConfirmed or PurchaseOrderStatus.SupplierRejected;

    /// <summary>
    /// Statuses in which goods can be received. Approved counts too: a supplier without a portal login never confirms
    /// online, and goods arriving at the door are the confirmation.
    /// </summary>
    public static bool IsReceivable(PurchaseOrderStatus status) => status is PurchaseOrderStatus.Approved
        or PurchaseOrderStatus.SupplierConfirmed or PurchaseOrderStatus.PartiallyReceived;

    /// <summary>Statuses in which the supplier can see the order (from approval on, unless it never got there).</summary>
    public static bool IsVisibleToSupplier(PurchaseOrderStatus status) => status is PurchaseOrderStatus.Approved
        or PurchaseOrderStatus.SupplierConfirmed or PurchaseOrderStatus.SupplierRejected or PurchaseOrderStatus.PartiallyReceived
        or PurchaseOrderStatus.Received or PurchaseOrderStatus.Closed;
}

/// <summary>
/// An order to a supplier. It never changes stock (rule R3): only posted goods receipts do. A financial record: it is
/// never deleted, only cancelled or closed.
/// </summary>
public sealed class PurchaseOrder : AuditableEntity, IFinancialRecord, IConcurrencyVersioned
{
    public const int NotesLength = 1000;
    public const int ReasonLength = 500;

    public required string PoNumber { get; set; }

    public int SupplierId { get; set; }

    public Supplier? Supplier { get; set; }

    /// <summary>Warehouse the goods are delivered to.</summary>
    public int WarehouseId { get; set; }

    public Warehouse? Warehouse { get; set; }

    /// <summary>Business date (Asia/Dhaka) the order was raised.</summary>
    public DateOnly OrderDate { get; set; }

    public DateOnly? ExpectedDeliveryDate { get; set; }

    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.Draft;

    /// <summary>Sum of line totals, recomputed on the server on every save.</summary>
    public decimal Subtotal { get; set; }

    /// <summary>Amount of the order (equals <see cref="Subtotal"/> until charges or taxes are added).</summary>
    public decimal TotalAmount { get; set; }

    public string? Notes { get; set; }

    public DateTime? SubmittedAt { get; set; }

    public string? SubmittedById { get; set; }

    public string? ApprovedById { get; set; }

    public DateTime? ApprovedAt { get; set; }

    /// <summary>The approver's note, or the reason given when the order was rejected.</summary>
    public string? ApprovalNote { get; set; }

    public string? RejectedById { get; set; }

    public DateTime? RejectedAt { get; set; }

    public string? CancelledById { get; set; }

    public DateTime? CancelledAt { get; set; }

    public string? CancellationReason { get; set; }

    public string? ClosedById { get; set; }

    public DateTime? ClosedAt { get; set; }

    public string? CloseReason { get; set; }

    /// <summary>When the supplier confirmed or declined the order in the portal.</summary>
    public DateTime? SupplierRespondedAt { get; set; }

    /// <summary>The supplier's portal login that confirmed or declined the order.</summary>
    public string? SupplierRespondedById { get; set; }

    /// <summary>The supplier's reason for declining.</summary>
    public string? SupplierRejectionReason { get; set; }

    public Guid Version { get; set; }

    public List<PurchaseOrderLine> Lines { get; } = [];
}

/// <summary>One variant on a purchase order. Received/accepted quantities are maintained by goods receiving.</summary>
public sealed class PurchaseOrderLine : Entity
{
    public int PurchaseOrderId { get; set; }

    public PurchaseOrder? PurchaseOrder { get; set; }

    public int VariantId { get; set; }

    public ProductVariant? Variant { get; set; }

    public int QuantityOrdered { get; set; }

    /// <summary>Agreed cost per unit (4 decimals, like average cost).</summary>
    public decimal UnitCost { get; set; }

    /// <summary>Accepted + rejected so far; never more than ordered.</summary>
    public int QuantityReceived { get; set; }

    public int QuantityAccepted { get; set; }

    /// <summary>Quantity × unit cost, rounded to the paisa.</summary>
    public static decimal LineTotal(int quantity, decimal unitCost) =>
        decimal.Round(quantity * unitCost, 2, MidpointRounding.AwayFromZero);
}
