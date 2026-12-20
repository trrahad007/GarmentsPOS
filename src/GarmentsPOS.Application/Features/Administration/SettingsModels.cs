namespace GarmentsPOS.Application.Features.Administration;

/// <summary>The business settings an administrator or manager may change (SYS-03). Money in taka, rates in percent.</summary>
public sealed record BusinessSettings
{
    public string ShopName { get; init; } = string.Empty;

    public string? ShopAddress { get; init; }

    public string? ShopPhone { get; init; }

    public string? ShopVatRegistration { get; init; }

    public string? InvoiceFooter { get; init; }

    public decimal VatRatePercent { get; init; }

    public decimal MaxDiscountPercent { get; init; }

    public decimal RegisterVarianceThreshold { get; init; }

    public int ReturnWindowDays { get; init; }

    public decimal ReturnAutoApproveLimit { get; init; }

    public bool CancelSameDayOnly { get; init; } = true;

    public bool BlockPurchaseOrderSelfApproval { get; init; }
}

public static class SettingLimits
{
    public const int ShopNameLength = 100;
    public const int AddressLength = 300;
    public const int PhoneLength = 30;
    public const int VatRegistrationLength = 30;
    public const int FooterLength = 300;
    public const decimal MaxVarianceThreshold = 1_000_000m;
    public const int MaxReturnWindowDays = 365;
    public const decimal MaxReturnAutoApproveLimit = 10_000_000m;
}

/// <summary>A stock balance that doesn't equal its ledger rows.</summary>
public sealed record StockHealthIssue(string Sku, string Warehouse, int OnHand, int LedgerTotal);

/// <summary>A document whose paid-amount cache doesn't match its posted payments.</summary>
public sealed record PaymentHealthIssue(string Document, decimal Cached, decimal FromPayments);

public sealed record HealthReport(DateTime CheckedAtLocal, IReadOnlyList<StockHealthIssue> Stock, IReadOnlyList<PaymentHealthIssue> Payments)
{
    public bool IsHealthy => Stock.Count == 0 && Payments.Count == 0;
}
