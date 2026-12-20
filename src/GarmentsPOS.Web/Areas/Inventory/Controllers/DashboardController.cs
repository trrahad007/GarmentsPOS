using GarmentsPOS.Application.Features.Dashboards;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Inventory.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Inventory.Controllers;

/// <summary>Inventory officer dashboard (DSH-05): stock, deliveries to receive, rejections and adjustments waiting.</summary>
[Area("Inventory")]
[Authorize(Policy = Permissions.Dashboards.Inventory)]
public sealed class DashboardController(StockQueryService stock, DashboardService dashboards) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(new InventoryDashboardViewModel(await stock.GetSummaryAsync(cancellationToken), await dashboards.GetInventoryOverviewAsync(cancellationToken)));
}
