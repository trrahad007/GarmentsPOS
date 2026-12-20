namespace GarmentsPOS.Application.Features.Sales;

/// <summary>A cart line as the POS sends it: what and how many, plus the discount the cashier asked for. No prices.</summary>
public sealed record CartLine(int VariantId, int Quantity, Discount? LineDiscount = null);

/// <summary>Money handed over in one method (cash, card, bKash …). Cash may exceed the total; the change is returned.</summary>
public sealed record Tender(int PaymentMethodId, decimal Amount, string? Reference = null);

/// <summary>A manager's login and password typed in at the counter to approve a discount above the cashier's limit.</summary>
public sealed record ManagerOverride(string Login, string Password);

public sealed record CheckoutRequest(
    Guid IdempotencyKey,
    IReadOnlyList<CartLine> Lines,
    IReadOnlyList<Tender> Tenders,
    Discount? InvoiceDiscount = null,
    int? CustomerId = null,
    ManagerOverride? Override = null,
    string? Notes = null,
    bool AllowExchangeCredit = false);

public sealed record CheckoutResult(int SaleId, string InvoiceNumber, decimal GrandTotal, decimal Paid, decimal Due, decimal Change, bool WasRepeat);

/// <summary>A priced line for the POS preview, with what the cashier needs to recognise it.</summary>
public sealed record PreviewLine(PricedLine Pricing, string Sku, string ProductName, string ColorName, string SizeName, int Available);

/// <summary>Server-calculated totals for the cart on the POS screen (display only: checkout prices again).</summary>
public sealed record CartPreview(PricedSale Sale, IReadOnlyList<PreviewLine> Lines, bool CashierMayDiscount);

public static class CheckoutErrors
{
    public const string NoRegister = "sale.no_register";
    public const string Override = "sale.discount_override";
    public const string Insufficient = "sale.insufficient_stock";
}
