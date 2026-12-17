using GarmentsPOS.Domain.Common;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.People;

namespace GarmentsPOS.Domain.Purchasing;

public enum PurchaseReturnStatus
{
    /// <summary>Waiting for a manager; nothing has moved.</summary>
    PendingApproval,

    /// <summary>Posted: stock out (goods from stock), rejections resolved (rejected goods), supplier credited.</summary>
    Approved,

    /// <summary>A manager turned it down; nothing moved.</summary>
    Rejected,

    /// <summary>Approved and handed to the supplier (with a courier or challan reference).</summary>
    Dispatched,
}

/// <summary>
/// Goods sent back to a supplier from one goods receipt (RET-02; docs/BUSINESS_WORKFLOWS.md §4). A line either takes
/// goods back out of stock (found faulty after they were accepted) or sends back goods rejected at receiving
/// (<see cref="PurchaseReturnLine.RejectionId"/>). Only goods that were in stock were paid for, so only those lines
/// credit the supplier (<see cref="CreditAmount"/>), which lowers what the shop owes on the receipt.
/// </summary>
public sealed class PurchaseReturn : AuditableEntity, IFinancialRecord, IConcurrencyVersioned
{
    public const int ReasonLength = 500;
    public const int ReferenceLength = 100;

    public required string ReturnNumber { get; set; }

    public int GoodsReceiptId { get; set; }

    public GoodsReceipt? GoodsReceipt { get; set; }

    public int SupplierId { get; set; }

    public Supplier? Supplier { get; set; }

    public int WarehouseId { get; set; }

    public required string Reason { get; set; }

    public PurchaseReturnStatus Status { get; set; } = PurchaseReturnStatus.PendingApproval;

    /// <summary>Σ quantity × unit cost of lines taken from stock: what the supplier owes back.</summary>
    public decimal CreditAmount { get; set; }

    public DateTime RequestedAt { get; set; }

    public string? RequestedById { get; set; }

    public string? ApprovedById { get; set; }

    public DateTime? ApprovedAt { get; set; }

    public string? RejectedById { get; set; }

    public DateTime? RejectedAt { get; set; }

    public string? RejectionReason { get; set; }

    public DateTime? DispatchedAt { get; set; }

    public string? DispatchedById { get; set; }

    public string? DispatchReference { get; set; }

    public Guid Version { get; set; }

    public List<PurchaseReturnLine> Lines { get; } = [];
}

public sealed class PurchaseReturnLine : Entity
{
    public int PurchaseReturnId { get; set; }

    public PurchaseReturn? PurchaseReturn { get; set; }

    public int GoodsReceiptLineId { get; set; }

    public GoodsReceiptLine? GoodsReceiptLine { get; set; }

    public int VariantId { get; set; }

    public int Quantity { get; set; }

    /// <summary>The receipt line's cost.</summary>
    public decimal UnitCost { get; set; }

    /// <summary>Set when the goods are ones rejected at receiving (no stock change, no credit).</summary>
    public int? RejectionId { get; set; }

    public Rejection? Rejection { get; set; }

    public bool FromStock => RejectionId is null;
}
