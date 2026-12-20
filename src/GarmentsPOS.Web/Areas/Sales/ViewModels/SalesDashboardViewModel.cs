using System.Globalization;
using System.Text.Json;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Features.Sales;

namespace GarmentsPOS.Web.Areas.Sales.ViewModels;

public sealed record SalesDashboardViewModel(SalesSummary? Today, SalesSummary? Week, RegisterSessionDetails? Register, bool CanOperateRegister, PagedResult<SaleRow> LatestInvoices)
{
    /// <summary>Chart JSON (see wwwroot/js/charts.js): own net revenue for each of the last 7 days.</summary>
    public string? WeekChart => Week is null ? null : JsonSerializer.Serialize(new
    {
        type = "bar",
        money = true,
        labels = Week.Days.Select(d => d.Date.ToString("ddd d", CultureInfo.InvariantCulture)),
        series = new object[] { new { label = "Net revenue", data = Week.Days.Select(d => d.NetRevenue), tone = "blue", kind = "bar" } },
    });
}
