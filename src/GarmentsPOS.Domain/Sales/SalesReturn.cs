using GarmentsPOS.Domain.Common;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.People;

namespace GarmentsPOS.Domain.Sales;

public enum SalesReturnStatus
{
    /// <summary>Outside the return window or above the refund limit: waits for a manager; nothing has moved yet.</summary>
    PendingApproval,

    /// <summary>Done: stock back (or held as damaged), the sale's returned quantities and due updated, money refunded.</summary>
    Completed,

    /// <summary>A manager turned it down; nothing moved.</summary>
    Rejected,
}

public enum ReturnCondition
{
    /// <summary>Goes back on the shelf (stock increases).</summary>
    Resellable,

    /// <summary>Held apart as a rejection with a reason (no stock change).</summary>
    Damaged,
}

/// <summary>
/// Goods a customer brings back from a sale (RET-01; docs/BUSINESS_WORKFLOWS.md §3). Each line points at the exact sale
/// line, so returnable quantities and refunds are checked against what was sold. The refund first reduces what is still
/// due on the sale; the rest is paid back (<see cref="MoneyRefund"/>) by an outbound payment allocated to this return.
/// </summary>
public sealed class SalesReturn : AuditableEntity, IFinancialRecord, IConcurrencyVersioned
{
    public const int ReasonLength = 500;

    public required string ReturnNumber { get; set; }

    public int SaleId { get; set; }

    public Sale? Sale { get; set; }

    public int? CustomerId { get; set; }

    public Customer? Customer { get; set; }

    /// <summary>Where resellable goods go back (the sale's warehouse).</summary>
    public int WarehouseId { get; set; }

    public DateTime ReturnAt { get; set; }

    public DateOnly BusinessDate { get; set; }

    public required string Reason { get; set; }

    public SalesReturnStatus Status { get; set; } = SalesReturnStatus.PendingApproval;

    /// <summary>Σ line refunds (quantity × the line's net unit price).</summary>
    public decimal RefundTotal { get; set; }

    /// <summary>Part of the refund that reduced what was still due on the sale.</summary>
    public decimal DueReduced { get; set; }

    /// <summary>Part of the refund paid back to the customer (RefundTotal − DueReduced).</summary>
    public decimal MoneyRefund { get; set; }

    /// <summary>Cache of posted outbound payments allocated to this return (kept by the payment service).</summary>
    public decimal RefundPaid { get; set; }

    /// <summary>How the money is paid back (cash, or the method the customer paid with).</summary>
    public int? RefundPaymentMethodId { get; set; }

    public string? RefundReference { get; set; }

    /// <summary>The login that took the return at the counter.</summary>
    public string? ProcessedById { get; set; }

    public string? ApprovedById { get; set; }

    public DateTime? ApprovedAt { get; set; }

    public string? RejectedById { get; set; }

    public DateTime? RejectedAt { get; set; }

    public string? RejectionReason { get; set; }

    public Guid Version { get; set; }

    /// <summary>The sale this return was exchanged for (RET-03): its refund paid for that sale as exchange credit.</summary>
    public int? ExchangeSaleId { get; set; }

    public List<SalesReturnLine> Lines { get; } = [];
}

public sealed class SalesReturnLine : Entity
{
    public int SalesReturnId { get; set; }

    public SalesReturn? SalesReturn { get; set; }

    public int SaleLineId { get; set; }

    public SaleLine? SaleLine { get; set; }

    public int VariantId { get; set; }

    public int Quantity { get; set; }

    public ReturnCondition Condition { get; set; }

    public decimal RefundAmount { get; set; }

    /// <summary>The sale line's cost snapshot: resellable goods go back at this cost.</summary>
    public decimal UnitCost { get; set; }

    /// <summary>Required for damaged goods.</summary>
    public int? RejectionReasonId { get; set; }

    public RejectionReason? RejectionReason { get; set; }
}
