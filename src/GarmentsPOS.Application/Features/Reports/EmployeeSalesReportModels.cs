using GarmentsPOS.Application.Common.Time;

namespace GarmentsPOS.Application.Features.Reports;

public sealed record EmployeeSalesReportQuery(DateRangePreset Preset = DateRangePreset.ThisMonth, DateOnly? From = null, DateOnly? To = null);

/// <summary>
/// One salesperson's figures in the range, amounts excluding VAT. <see cref="GrossProfit"/> is null without
/// <c>reports.profit</c>. Register figures are for sessions they opened that closed in the range.
/// </summary>
public sealed record EmployeeSales(
    int EmployeeId,
    string Name,
    string Code,
    int Sales,
    int Units,
    decimal GrossSales,
    int Returns,
    decimal ReturnsValue,
    decimal Discounts,
    int OverrideSales,
    int CancelledSales,
    int SessionsClosed,
    decimal CashVariance,
    decimal? GrossProfit)
{
    public decimal NetSales => GrossSales - ReturnsValue;

    public decimal? AverageSale => Sales == 0 ? null : decimal.Round(GrossSales / Sales, 2, MidpointRounding.AwayFromZero);

    /// <summary>Returns as a share of gross sales, in percent (1 dp).</summary>
    public decimal? ReturnRatePercent => GrossSales == 0m ? null : decimal.Round(ReturnsValue / GrossSales * 100m, 1, MidpointRounding.AwayFromZero);
}

public sealed record EmployeeSalesReport(DateRange Range, bool ShowsProfit, IReadOnlyList<EmployeeSales> Employees)
{
    public int Sales => Employees.Sum(e => e.Sales);

    public decimal GrossSales => Employees.Sum(e => e.GrossSales);

    public decimal ReturnsValue => Employees.Sum(e => e.ReturnsValue);

    public decimal NetSales => Employees.Sum(e => e.NetSales);

    public decimal Discounts => Employees.Sum(e => e.Discounts);

    public decimal CashVariance => Employees.Sum(e => e.CashVariance);

    public decimal? GrossProfit => ShowsProfit ? Employees.Sum(e => e.GrossProfit ?? 0m) : null;

    public bool HasActivity => Employees.Count > 0;
}
