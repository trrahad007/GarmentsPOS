using GarmentsPOS.Application.Common.Time;

namespace GarmentsPOS.Application.Features.Reports;

public sealed record PurchasingReportQuery(DateRangePreset Preset = DateRangePreset.ThisMonth, DateOnly? From = null, DateOnly? To = null, int? SupplierId = null);

/// <summary>
/// One supplier's purchasing in the range. <see cref="Paid"/> and <see cref="OwedNow"/> are null for viewers without
/// <c>finance.balances.view</c>; <see cref="OwedNow"/> is today's balance, whatever the range.
/// </summary>
public sealed record SupplierPurchasing(
    int SupplierId,
    string Supplier,
    string Code,
    int Orders,
    decimal Ordered,
    int Receipts,
    int LateReceipts,
    decimal Accepted,
    int UnitsAccepted,
    int UnitsRejected,
    decimal Returned,
    decimal? Paid,
    decimal? OwedNow)
{
    /// <summary>Refused share of the units inspected, in percent (1 dp); null when nothing was inspected.</summary>
    public decimal? RejectionRatePercent => UnitsAccepted + UnitsRejected == 0
        ? null
        : decimal.Round(UnitsRejected * 100m / (UnitsAccepted + UnitsRejected), 1, MidpointRounding.AwayFromZero);
}

public sealed record RejectionReasonTotal(string Reason, int Units);

public sealed record PurchasingReport(
    DateRange Range,
    bool ShowsMoneyOwed,
    int CancelledOrders,
    IReadOnlyList<SupplierPurchasing> Suppliers,
    IReadOnlyList<RejectionReasonTotal> RejectionReasons)
{
    public int Orders => Suppliers.Sum(s => s.Orders);

    public decimal Ordered => Suppliers.Sum(s => s.Ordered);

    public int Receipts => Suppliers.Sum(s => s.Receipts);

    public int LateReceipts => Suppliers.Sum(s => s.LateReceipts);

    public decimal Accepted => Suppliers.Sum(s => s.Accepted);

    public int UnitsAccepted => Suppliers.Sum(s => s.UnitsAccepted);

    public int UnitsRejected => Suppliers.Sum(s => s.UnitsRejected);

    public decimal Returned => Suppliers.Sum(s => s.Returned);

    public decimal? Paid => ShowsMoneyOwed ? Suppliers.Sum(s => s.Paid ?? 0m) : null;

    public decimal? OwedNow => ShowsMoneyOwed ? Suppliers.Sum(s => s.OwedNow ?? 0m) : null;

    public decimal? RejectionRatePercent => UnitsAccepted + UnitsRejected == 0
        ? null
        : decimal.Round(UnitsRejected * 100m / (UnitsAccepted + UnitsRejected), 1, MidpointRounding.AwayFromZero);

    public bool HasActivity => Suppliers.Count > 0 || CancelledOrders > 0;
}
