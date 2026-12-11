using GarmentsPOS.Application.Security;
using GarmentsPOS.Application.Features.Dashboards;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Supplier.Controllers;

[Area("Supplier")]
[Authorize(Policy = Permissions.Dashboards.Supplier)]
public sealed class DashboardController(DashboardService dashboards) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await dashboards.GetOwnSupplierProfileAsync(cancellationToken));
}
