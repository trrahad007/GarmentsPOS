using GarmentsPOS.Application.Common.Time;

namespace GarmentsPOS.Application.Features.Reports;

public sealed record SalesSummaryQuery(DateRangePreset Preset = DateRangePreset.Last7Days, DateOnly? From = null, DateOnly? To = null);

/// <summary>One business day, every day of the range included (zero when nothing happened), for charts and reports.</summary>
public sealed record SalesDay(DateOnly Date, int Sales, int Units, decimal GrossSales, int ReturnsCount, decimal Returns, decimal Tax, decimal CostOfGoodsSold)
{
    public decimal NetRevenue => GrossSales - Returns;

    public decimal GrossProfit => NetRevenue - CostOfGoodsSold;
}

/// <summary>Net units and revenue by product category (sales less returns).</summary>
public sealed record CategorySales(string Category, int Units, decimal NetRevenue);

public sealed record TopProduct(int ProductId, string ProductName, int Units, decimal NetRevenue);

public sealed record PaymentMix(string Method, decimal Amount);

/// <summary>Sales figures for a range of business dates (BUSINESS_WORKFLOWS §9; amounts exclude VAT).</summary>
public sealed record SalesSummary(
    DateRange Range,
    DateRangePreset Preset,
    int SalesCount,
    int UnitsSold,
    decimal GrossSales,
    int ReturnsCount,
    decimal Returns,
    decimal CostOfGoodsSold,
    IReadOnlyList<SalesDay> Days,
    IReadOnlyList<TopProduct> TopProducts,
    IReadOnlyList<PaymentMix> Payments,
    IReadOnlyList<CategorySales> Categories,
    decimal Tax)
{
    public decimal NetRevenue => GrossSales - Returns;

    public decimal GrossProfit => NetRevenue - CostOfGoodsSold;

    public decimal? GrossMarginPercent => NetRevenue == 0m ? null : decimal.Round(GrossProfit / NetRevenue * 100m, 1, MidpointRounding.AwayFromZero);

    /// <summary>Average sale before returns, excluding VAT; null without sales.</summary>
    public decimal? AverageSale => SalesCount == 0 ? null : decimal.Round(GrossSales / SalesCount, 2, MidpointRounding.AwayFromZero);
}

/// <summary>What waits for a manager's decision.</summary>
public sealed record PendingApprovals(int PurchaseOrders, int SalesReturns, int StockAdjustments, int PurchaseReturns)
{
    public int Total => PurchaseOrders + SalesReturns + StockAdjustments + PurchaseReturns;
}

public sealed record ManagerOverview(SalesSummary Sales, decimal CustomerDues, int CustomersOwing, decimal SupplierPayables, int OpenRegisters, PendingApprovals Approvals);
