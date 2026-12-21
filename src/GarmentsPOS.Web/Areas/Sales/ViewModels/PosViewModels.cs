using GarmentsPOS.Application.Features.Sales;

namespace GarmentsPOS.Web.Areas.Sales.ViewModels;

public sealed record PosPageViewModel(
    PosSession Session,
    IReadOnlyList<PosCategory> Categories,
    IReadOnlyList<PosPaymentMethod> PaymentMethods,
    decimal MaxDiscountPercent,
    bool CashierMayDiscount,
    IReadOnlyList<PosItemGroup> ItemGroups,
    bool CanAddCustomers);

/// <summary>A discount as the POS script sends it: kind "amount" or "percent" and a value.</summary>
public sealed class PosDiscountDto
{
    public string? Kind { get; set; }

    public decimal Value { get; set; }

    public Discount? ToDiscount() => Value == 0m ? null
        : string.Equals(Kind, "percent", StringComparison.OrdinalIgnoreCase) ? Discount.Percent(Value) : Discount.Amount(Value);
}

public sealed class PosLineDto
{
    public int VariantId { get; set; }

    public int Quantity { get; set; }

    public PosDiscountDto? Discount { get; set; }
}

public sealed class PosTenderDto
{
    public int MethodId { get; set; }

    public decimal Amount { get; set; }

    public string? Reference { get; set; }
}

/// <summary>The cart the POS script posts. It carries no prices or totals: the server works those out.</summary>
public sealed class PosCartDto
{
    public Guid Key { get; set; }

    public List<PosLineDto> Lines { get; set; } = [];

    public PosDiscountDto? InvoiceDiscount { get; set; }

    public int? CustomerId { get; set; }

    public List<PosTenderDto> Tenders { get; set; } = [];

    public string? OverrideLogin { get; set; }

    public string? OverridePassword { get; set; }

    public string? Notes { get; set; }

    /// <summary>A note to recognise a held cart by (POS-08).</summary>
    public string? Label { get; set; }

    public IReadOnlyList<CartLine> CartLines() => Lines.Select(l => new CartLine(l.VariantId, l.Quantity, l.Discount?.ToDiscount())).ToList();

    public HoldRequest ToHold() => new(
        Lines.Select(l => new HoldLine(l.VariantId, l.Quantity, l.Discount is { } d && !string.Equals(d.Kind, "percent", StringComparison.OrdinalIgnoreCase) ? d.Value : 0m)).ToList(),
        InvoiceDiscount?.ToDiscount(), CustomerId, Label);

    public CheckoutRequest ToCheckout() => new(
        Key, CartLines(), Tenders.Select(t => new Tender(t.MethodId, t.Amount, t.Reference)).ToList(), InvoiceDiscount?.ToDiscount(), CustomerId,
        string.IsNullOrWhiteSpace(OverrideLogin) ? null : new ManagerOverride(OverrideLogin, OverridePassword ?? string.Empty), Notes);
}
