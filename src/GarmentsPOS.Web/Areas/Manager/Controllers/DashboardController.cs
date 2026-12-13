using GarmentsPOS.Application.Security;
using GarmentsPOS.Application.Features.Dashboards;
using GarmentsPOS.Application.Features.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Manager.Controllers;

[Area("Manager")]
[Authorize(Policy = Permissions.Dashboards.Manager)]
public sealed class DashboardController(DashboardService dashboards, StockQueryService stock) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        ViewData["Stock"] = await stock.GetSummaryAsync(cancellationToken);
        return View(await dashboards.GetManagerDashboardAsync(cancellationToken));
    }
}
