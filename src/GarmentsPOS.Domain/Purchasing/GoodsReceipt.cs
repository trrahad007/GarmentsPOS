using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Common;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.People;

namespace GarmentsPOS.Domain.Purchasing;

/// <summary>
/// Goods received against a purchase order, inspected line by line (docs/BUSINESS_WORKFLOWS.md §1 steps 6–7). Saving a
/// receipt posts it: accepted quantities go into stock, rejected quantities are recorded as <see cref="Rejection"/>s
/// and never become stock. Posted receipts are immutable and never deleted; corrections go through purchase returns
/// or stock adjustments. <see cref="AcceptedTotal"/> is what the shop owes the supplier for this delivery.
/// </summary>
public sealed class GoodsReceipt : AuditableEntity, IFinancialRecord, IConcurrencyVersioned
{
    public const int InvoiceNumberLength = 50;
    public const int NotesLength = 1000;

    public required string GrnNumber { get; set; }

    public int PurchaseOrderId { get; set; }

    public PurchaseOrder? PurchaseOrder { get; set; }

    /// <summary>Copied from the order so supplier-facing queries can filter receipts directly.</summary>
    public int SupplierId { get; set; }

    public Supplier? Supplier { get; set; }

    public int WarehouseId { get; set; }

    public Warehouse? Warehouse { get; set; }

    /// <summary>The supplier's invoice or challan number for this delivery; unique per supplier.</summary>
    public string? SupplierInvoiceNumber { get; set; }

    /// <summary>When the receipt was posted (UTC).</summary>
    public DateTime ReceivedAt { get; set; }

    /// <summary>Business date (Asia/Dhaka) of the receipt.</summary>
    public DateOnly ReceivedOn { get; set; }

    public string? ReceivedById { get; set; }

    /// <summary>Σ accepted × unit cost, rounded per line: the amount payable for this delivery.</summary>
    public decimal AcceptedTotal { get; set; }

    public string? Notes { get; set; }

    /// <summary>
    /// Σ posted payment allocations to this receipt: a cache kept by <c>PaymentService</c> (source of truth: the
    /// allocations). Outstanding = <see cref="AcceptedTotal"/> − this. The version token stops two payments overpaying.
    /// </summary>
    public decimal PaidAmount { get; set; }

    /// <summary>Σ credit of approved purchase returns (RET-02): owed = AcceptedTotal − ReturnedAmount − PaidAmount.</summary>
    public decimal ReturnedAmount { get; set; }

    public Guid Version { get; set; }

    public List<GoodsReceiptLine> Lines { get; } = [];
}

/// <summary>One inspected order line: received = accepted + rejected.</summary>
public sealed class GoodsReceiptLine : Entity
{
    public const int NotesLength = 500;

    public int GoodsReceiptId { get; set; }

    public GoodsReceipt? GoodsReceipt { get; set; }

    public int PurchaseOrderLineId { get; set; }

    public PurchaseOrderLine? PurchaseOrderLine { get; set; }

    public int VariantId { get; set; }

    public ProductVariant? Variant { get; set; }

    public int QuantityReceived { get; set; }

    public int QuantityAccepted { get; set; }

    public int QuantityRejected { get; set; }

    /// <summary>Required when anything was rejected.</summary>
    public int? RejectionReasonId { get; set; }

    public RejectionReason? RejectionReason { get; set; }

    /// <summary>The order line's agreed cost per unit.</summary>
    public decimal UnitCost { get; set; }

    public string? InspectionNotes { get; set; }
}
