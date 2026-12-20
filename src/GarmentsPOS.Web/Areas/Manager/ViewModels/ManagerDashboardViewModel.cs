using System.Globalization;
using System.Text.Json;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Dashboards;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.Purchasing;
using GarmentsPOS.Application.Features.Reports;

namespace GarmentsPOS.Web.Areas.Manager.ViewModels;

public sealed record ManagerDashboardViewModel(
    SalesSummaryQuery Query,
    ManagerOverview? Overview,
    IReadOnlyList<string> Errors,
    ManagerDashboard People,
    StockSummary Stock,
    PagedResult<PurchaseOrderRow> AwaitingApproval);

/// <summary>Builds the JSON that <c>wwwroot/js/charts.js</c> reads from <c>data-gp-chart</c>.</summary>
public static class DashboardCharts
{
    public static string DailySales(IReadOnlyList<SalesDay> days) => JsonSerializer.Serialize(new
    {
        type = "bar",
        money = true,
        labels = days.Select(d => d.Date.ToString(days.Count > 31 ? "d MMM" : "ddd d", CultureInfo.InvariantCulture)),
        series = new object[]
        {
            new { label = "Net revenue", data = days.Select(d => d.NetRevenue), tone = "blue", kind = "bar" },
            new { label = "Gross profit", data = days.Select(d => d.GrossProfit), tone = "success", kind = "line" },
        },
    });
}
