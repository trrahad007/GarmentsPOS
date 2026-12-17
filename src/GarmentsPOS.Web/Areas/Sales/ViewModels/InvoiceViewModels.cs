using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Sales;

namespace GarmentsPOS.Web.Areas.Sales.ViewModels;

/// <summary>Paper an invoice is printed on: an 80 mm thermal roll at the till, or an A4 sheet.</summary>
public enum InvoicePaper
{
    Receipt,
    A4,
}

public sealed record InvoiceListViewModel(PagedResult<SaleRow> Rows, SaleQuery Query, bool ShowSalesperson)
{
    public bool IsFiltered => !string.IsNullOrWhiteSpace(Query.Search) || Query.Status is not null || Query.From is not null || Query.To is not null;
}

public sealed record InvoiceDetailsViewModel(
    SaleDetails Sale,
    bool SeesAllSales,
    SaleCancellationPlan? Cancellation = null,
    IReadOnlyList<string>? Errors = null,
    string? CancelReason = null,
    bool CanCollectDue = false,
    bool CanTakeReturn = false,
    IReadOnlyList<SalesReturnRow>? Returns = null);

/// <summary>The cancel form: the sale's version (to refuse stale pages) and the reason.</summary>
public sealed class CancelSaleInput
{
    public Guid Version { get; set; }

    public string? Reason { get; set; }
}

public sealed record InvoicePrintViewModel(SaleDetails Sale, ShopProfile Shop, InvoicePaper Paper, bool AutoPrint)
{
    public bool IsReceipt => Paper == InvoicePaper.Receipt;
}

public static class InvoiceLabels
{
    public static (string Text, string Badge) Status(SaleStatus status) => status switch
    {
        SaleStatus.Completed => ("Completed", "gp-badge--success"),
        _ => ("Cancelled", "gp-badge--danger"),
    };

    /// <summary>"Paid", "Due ৳500.00" or "—" for a cancelled sale.</summary>
    public static (string Text, string Badge) Balance(SaleStatus status, decimal due) => (status, due) switch
    {
        (SaleStatus.Cancelled, _) => ("—", "gp-badge--neutral"),
        (_, 0m) => ("Paid", "gp-badge--success"),
        _ => ($"Due {Formatting.Money.Format(due)}", "gp-badge--warning"),
    };

    public static string Variant(SaleLineDetails line) => $"{line.ColorName} · {line.SizeName}";

    public static bool Voided(SalePaymentDetails payment) => payment.Status == PaymentStatus.Voided;
}
