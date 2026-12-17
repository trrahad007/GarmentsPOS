using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Common;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.People;

namespace GarmentsPOS.Domain.Sales;

public enum SaleStatus
{
    Completed,
    Cancelled,
}

/// <summary>
/// A completed sale (invoice). Every amount was worked out on the server by <c>PricingCalculator</c> at checkout.
/// <see cref="PaidAmount"/> and <see cref="DueAmount"/> are caches of the posted payment allocations (kept by
/// <c>PaymentService</c>); the version token stops two payments settling the same due. A financial record: cancelled,
/// never deleted.
/// </summary>
public sealed class Sale : AuditableEntity, IFinancialRecord, IConcurrencyVersioned
{
    public const int NotesLength = 500;

    public required string InvoiceNumber { get; set; }

    /// <summary>Null for a walk-in sale, which can never leave a due.</summary>
    public int? CustomerId { get; set; }

    public Customer? Customer { get; set; }

    public int SalespersonId { get; set; }

    public Employee? Salesperson { get; set; }

    public int CashRegisterSessionId { get; set; }

    public CashRegisterSession? CashRegisterSession { get; set; }

    public int WarehouseId { get; set; }

    public Warehouse? Warehouse { get; set; }

    public DateTime SaleAt { get; set; }

    /// <summary>Business date (Asia/Dhaka).</summary>
    public DateOnly BusinessDate { get; set; }

    public decimal Subtotal { get; set; }

    public decimal LineDiscountTotal { get; set; }

    public decimal InvoiceDiscount { get; set; }

    /// <summary>VAT contained in <see cref="GrandTotal"/> (prices include VAT).</summary>
    public decimal TaxTotal { get; set; }

    public decimal GrandTotal { get; set; }

    public decimal PaidAmount { get; set; }

    public decimal DueAmount { get; set; }

    /// <summary>Cash handed back at the till (cash tendered beyond the total). The cash payment records only the cash kept.</summary>
    public decimal ChangeGiven { get; set; }

    /// <summary>Σ refunds of completed returns (RET-01).</summary>
    public decimal ReturnedAmount { get; set; }

    /// <summary>Part of <see cref="ReturnedAmount"/> that reduced the due: DueAmount = GrandTotal − PaidAmount − DueReducedByReturns.</summary>
    public decimal DueReducedByReturns { get; set; }

    public SaleStatus Status { get; set; } = SaleStatus.Completed;

    /// <summary>The manager who approved a discount above the cashier's limit.</summary>
    public string? DiscountApprovedById { get; set; }

    /// <summary>Sent by the POS screen with each checkout: a repeated submit returns the first sale instead of selling twice.</summary>
    public Guid IdempotencyKey { get; set; }

    public string? Notes { get; set; }

    public string? CancelledById { get; set; }

    public DateTime? CancelledAt { get; set; }

    public string? CancellationReason { get; set; }

    public Guid Version { get; set; }

    public List<SaleLine> Lines { get; } = [];
}

/// <summary>One sold variant, with the money split the calculator produced and the cost at the moment of sale.</summary>
public sealed class SaleLine : Entity
{
    public int SaleId { get; set; }

    public Sale? Sale { get; set; }

    public int VariantId { get; set; }

    public ProductVariant? Variant { get; set; }

    public int Quantity { get; set; }

    /// <summary>The selling price when sold.</summary>
    public decimal UnitPrice { get; set; }

    public decimal LineDiscount { get; set; }

    public decimal InvoiceDiscountShare { get; set; }

    public decimal TaxAmount { get; set; }

    public decimal LineTotal { get; set; }

    /// <summary>Line total per unit (4 decimals): the refund basis.</summary>
    public decimal NetUnitPrice { get; set; }

    /// <summary>The variant's average cost when sold (4 decimals), for profit.</summary>
    public decimal UnitCost { get; set; }

    public int QuantityReturned { get; set; }
}
