using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Dashboards;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.Purchasing;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.Web.Areas.Manager.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Manager.Controllers;

/// <summary>Manager dashboard (DSH-02): sales for the chosen dates, balances, approvals waiting and stock.</summary>
[Area("Manager")]
[Authorize(Policy = Permissions.Dashboards.Manager)]
public sealed class DashboardController(DashboardService dashboards, SalesSummaryService sales, StockQueryService stock, PurchaseOrderService orders) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(DateRangePreset? preset, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var query = new SalesSummaryQuery(preset ?? DateRangePreset.Last7Days, from, to);
        var overview = await sales.GetManagerOverviewAsync(query, cancellationToken);
        return View(new ManagerDashboardViewModel(
            query,
            overview.IsSuccess ? overview.Value : null,
            overview.IsSuccess ? [] : overview.Errors.Select(e => e.Message).ToList(),
            await dashboards.GetManagerDashboardAsync(cancellationToken),
            await stock.GetSummaryAsync(cancellationToken),
            await orders.ListAsync(new PurchaseOrderQuery(Status: PurchaseOrderStatus.PendingApproval, PageSize: 5), cancellationToken)));
    }
}
