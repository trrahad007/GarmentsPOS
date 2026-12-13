using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Inventory.Controllers;

[Area("Inventory")]
[Authorize(Policy = Permissions.Dashboards.Inventory)]
public sealed class DashboardController(StockQueryService stock) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) => View(await stock.GetSummaryAsync(cancellationToken));
}
