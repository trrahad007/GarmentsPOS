using GarmentsPOS.Domain.Common;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.Domain.Sales;

namespace GarmentsPOS.Domain.Finance;

public enum PaymentDirection
{
    /// <summary>Money received (customer payments, supplier refunds).</summary>
    Inbound,

    /// <summary>Money paid out (supplier payments, customer refunds).</summary>
    Outbound,
}

public enum PaymentStatus
{
    Posted,
    Voided,
}

/// <summary>
/// Money that moved in or out (docs/DATABASE_DESIGN.md §3.6). What it settles is recorded in
/// <see cref="Allocations"/>, so one payment can settle several documents and one document can be settled by several
/// payments (partial settlement, rule R8). A financial record: mistakes are voided with a reason, never deleted.
/// </summary>
public sealed class Payment : AuditableEntity, IFinancialRecord, IConcurrencyVersioned
{
    public const int ReferenceLength = 100;
    public const int NotesLength = 500;

    public required string PaymentNumber { get; set; }

    public PaymentDirection Direction { get; set; }

    public int PaymentMethodId { get; set; }

    public PaymentMethod? PaymentMethod { get; set; }

    public decimal Amount { get; set; }

    public DateTime PaidAt { get; set; }

    /// <summary>Business date (Asia/Dhaka).</summary>
    public DateOnly BusinessDate { get; set; }

    /// <summary>Card slip number, mobile-banking TrxID or bank reference; required when the method says so.</summary>
    public string? TransactionReference { get; set; }

    public int? CustomerId { get; set; }

    public Customer? Customer { get; set; }

    public int? SupplierId { get; set; }

    public Supplier? Supplier { get; set; }

    /// <summary>The register shift the cash went through, if any.</summary>
    public int? CashRegisterSessionId { get; set; }

    public CashRegisterSession? CashRegisterSession { get; set; }

    public string? Notes { get; set; }

    public PaymentStatus Status { get; set; } = PaymentStatus.Posted;

    public string? ReceivedOrPaidById { get; set; }

    public string? VoidedById { get; set; }

    public DateTime? VoidedAt { get; set; }

    public string? VoidReason { get; set; }

    public Guid Version { get; set; }

    public List<PaymentAllocation> Allocations { get; } = [];
}

/// <summary>
/// The part of a payment applied to one document. Exactly one target is set (check constraint). Targets: goods
/// receipts and sales; sales returns and purchase returns add theirs when they exist (RET-01, RET-02).
/// </summary>
public sealed class PaymentAllocation : Entity
{
    public int PaymentId { get; set; }

    public Payment? Payment { get; set; }

    public int? GoodsReceiptId { get; set; }

    public GoodsReceipt? GoodsReceipt { get; set; }

    public int? SaleId { get; set; }

    public Sale? Sale { get; set; }

    public int? SalesReturnId { get; set; }

    public SalesReturn? SalesReturn { get; set; }

    public decimal Amount { get; set; }
}
