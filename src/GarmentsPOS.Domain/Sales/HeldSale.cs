using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Common;
using GarmentsPOS.Domain.People;

namespace GarmentsPOS.Domain.Sales;

/// <summary>
/// A cart parked at the point of sale (POS-08) so the cashier can serve someone else and finish it later. It holds
/// what was asked for, never prices: resuming loads it back into the POS, which prices it again. It reserves no stock
/// and isn't a financial record, so it is deleted once resumed or discarded.
/// </summary>
public sealed class HeldSale : Entity
{
    public const int LabelLength = 60;

    public int EmployeeId { get; set; }

    public Employee? Employee { get; set; }

    public int? CustomerId { get; set; }

    public Customer? Customer { get; set; }

    /// <summary>A note to recognise the cart by, for example "Lady in blue, trying on".</summary>
    public string? Label { get; set; }

    /// <summary>"Amount" or "Percent" when an invoice discount was asked for.</summary>
    public string? InvoiceDiscountKind { get; set; }

    public decimal InvoiceDiscountValue { get; set; }

    public DateTime HeldAt { get; set; }

    public List<HeldSaleLine> Lines { get; } = [];
}

public sealed class HeldSaleLine : Entity
{
    public int HeldSaleId { get; set; }

    public HeldSale? HeldSale { get; set; }

    public int VariantId { get; set; }

    public ProductVariant? Variant { get; set; }

    public int Quantity { get; set; }

    /// <summary>The line discount in taka the cashier typed (0 for none).</summary>
    public decimal LineDiscount { get; set; }
}
