namespace GarmentsPOS.Application.Features.Sales;

public enum DiscountKind
{
    Amount,
    Percent,
}

/// <summary>A requested discount: a taka amount, or a percentage of what it applies to.</summary>
public sealed record Discount(DiscountKind Kind, decimal Value)
{
    public static Discount None { get; } = new(DiscountKind.Amount, 0m);

    public static Discount Amount(decimal value) => new(DiscountKind.Amount, value);

    public static Discount Percent(decimal value) => new(DiscountKind.Percent, value);

    public bool IsNone => Value == 0m;
}

/// <summary>
/// One cart line as the server sees it: the unit price is the variant's current selling price loaded on the server,
/// never a value from the client. The discount is what the cashier asked for.
/// </summary>
public sealed record PricingLine(int VariantId, int Quantity, decimal UnitPrice, Discount? LineDiscount = null);

/// <summary>
/// Shop settings the calculator needs. Prices are VAT-inclusive (docs/PROJECT_ARCHITECTURE.md, decision 1); the rate
/// is 0 until the shop sets one. Discounts above <see cref="MaxDiscountPercent"/> (per line or per invoice) need a
/// manager's override at checkout.
/// </summary>
public sealed record PricingPolicy(decimal VatRatePercent = 0m, decimal MaxDiscountPercent = 10m)
{
    public static PricingPolicy Default { get; } = new();
}

/// <param name="GrossAmount">Quantity × unit price.</param>
/// <param name="InvoiceDiscountShare">This line's part of the invoice discount.</param>
/// <param name="LineTotal">What the customer pays for the line, VAT included.</param>
/// <param name="TaxAmount">The VAT contained in <see cref="LineTotal"/>.</param>
/// <param name="NetUnitPrice">Line total per unit, to 4 decimals: the basis for refunds.</param>
/// <param name="LineDiscountPercent">The line discount as a percentage of the gross amount (for the discount limit).</param>
public sealed record PricedLine(
    int Index,
    int VariantId,
    int Quantity,
    decimal UnitPrice,
    decimal GrossAmount,
    decimal LineDiscount,
    decimal InvoiceDiscountShare,
    decimal LineTotal,
    decimal TaxAmount,
    decimal NetUnitPrice,
    decimal LineDiscountPercent);

/// <summary>A priced cart: what the customer pays and how it splits into discounts and VAT.</summary>
/// <param name="Subtotal">Σ gross amounts.</param>
/// <param name="InvoiceDiscount">The invoice discount in taka.</param>
/// <param name="InvoiceDiscountPercent">The invoice discount as a percentage of the total after line discounts.</param>
/// <param name="TaxTotal">The VAT contained in <paramref name="GrandTotal"/>.</param>
/// <param name="GrandTotal">What the customer pays, VAT included: Σ line totals.</param>
/// <param name="RequiresDiscountOverride">True when a line or the invoice discount is above the policy's limit (a manager must approve).</param>
public sealed record PricedSale(
    IReadOnlyList<PricedLine> Lines,
    decimal Subtotal,
    decimal LineDiscountTotal,
    decimal InvoiceDiscount,
    decimal InvoiceDiscountPercent,
    decimal TaxTotal,
    decimal GrandTotal,
    bool RequiresDiscountOverride)
{
    public decimal DiscountTotal => LineDiscountTotal + InvoiceDiscount;

    /// <summary>Revenue without VAT.</summary>
    public decimal NetOfTax => GrandTotal - TaxTotal;

    public int Units => Lines.Sum(l => l.Quantity);
}
