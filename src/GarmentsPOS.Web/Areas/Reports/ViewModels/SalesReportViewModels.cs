using System.Globalization;
using GarmentsPOS.Application.Features.Reports;

namespace GarmentsPOS.Web.Areas.Reports.ViewModels;

public enum SalesGrouping
{
    Day,
    Month,
}

/// <summary>One row of the sales report: a day or a month.</summary>
public sealed record SalesPeriod(string Label, int Sales, int Units, decimal GrossSales, decimal Returns, decimal Tax, decimal CostOfGoodsSold)
{
    public decimal NetRevenue => GrossSales - Returns;

    public decimal GrossProfit => NetRevenue - CostOfGoodsSold;
}

public sealed record SalesReportViewModel(SalesSummaryQuery Query, SalesGrouping Grouping, SalesSummary? Summary, IReadOnlyList<string> Errors, bool OwnOnly, bool CanSeeProfit)
{
    /// <summary>Days or months with activity (empty days are left out of the table).</summary>
    public IReadOnlyList<SalesPeriod> Periods => Summary is null ? [] : Grouping == SalesGrouping.Month
        ? Summary.Days.GroupBy(d => new DateOnly(d.Date.Year, d.Date.Month, 1))
            .Select(g => new SalesPeriod(g.Key.ToString("MMMM yyyy", CultureInfo.InvariantCulture), g.Sum(d => d.Sales), g.Sum(d => d.Units),
                g.Sum(d => d.GrossSales), g.Sum(d => d.Returns), g.Sum(d => d.Tax), g.Sum(d => d.CostOfGoodsSold)))
            .Where(p => p.Sales > 0 || p.Returns != 0m).ToList()
        : Summary.Days.Where(d => d.Sales > 0 || d.ReturnsCount > 0)
            .Select(d => new SalesPeriod(d.Date.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture), d.Sales, d.Units, d.GrossSales, d.Returns, d.Tax, d.CostOfGoodsSold))
            .ToList();
}
