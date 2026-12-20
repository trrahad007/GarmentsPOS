using GarmentsPOS.Application.Common.Time;

namespace GarmentsPOS.Application.Features.Reports;

public sealed record ProfitAndLossQuery(DateRangePreset Preset = DateRangePreset.ThisMonth, DateOnly? From = null, DateOnly? To = null);

public sealed record ExpenseByCategory(string Category, decimal Amount);

/// <summary>One business day of trading (days with no sales, returns, losses or expenses are left out).</summary>
public sealed record ProfitAndLossDay(DateOnly Date, decimal NetRevenue, decimal CostOfGoodsSold, decimal StockLosses, decimal Expenses)
{
    public decimal GrossProfit => NetRevenue - CostOfGoodsSold;

    public decimal NetProfit => GrossProfit - StockLosses - Expenses;
}

/// <summary>
/// Profit and loss for a range of Dhaka business dates (docs/BUSINESS_WORKFLOWS.md §9). All amounts exclude VAT.
/// Returns count on the day they were completed, at the cost recorded on the original sale line.
/// </summary>
public sealed record ProfitAndLossReport(
    DateRange Range,
    DateRangePreset Preset,
    int SalesCount,
    decimal GrossSales,
    int ReturnsCount,
    decimal Returns,
    decimal CostOfSales,
    decimal CostOfReturns,
    decimal AdjustmentLosses,
    decimal ScrappedLosses,
    IReadOnlyList<ExpenseByCategory> Expenses,
    decimal VatCollected,
    IReadOnlyList<ProfitAndLossDay> Days)
{
    public decimal NetRevenue => GrossSales - Returns;

    public decimal CostOfGoodsSold => CostOfSales - CostOfReturns;

    public decimal GrossProfit => NetRevenue - CostOfGoodsSold;

    /// <summary>Gross profit as a share of net revenue, in percent; null without revenue.</summary>
    public decimal? GrossMarginPercent => NetRevenue == 0m ? null : decimal.Round(GrossProfit / NetRevenue * 100m, 1, MidpointRounding.AwayFromZero);

    /// <summary>Stock written off: adjustments (net of found goods) and scrapped rejections the shop had paid for.</summary>
    public decimal StockLosses => AdjustmentLosses + ScrappedLosses;

    public decimal TotalExpenses => Expenses.Sum(e => e.Amount);

    public decimal NetProfit => GrossProfit - StockLosses - TotalExpenses;

    public bool HasActivity => SalesCount > 0 || ReturnsCount > 0 || StockLosses != 0m || TotalExpenses != 0m;
}

public static class ProfitAndLossErrors
{
    public const string Forbidden = "report.forbidden";
    public const string Range = "report.range";
}
