using GarmentsPOS.Application.Security;
using GarmentsPOS.Application.Features.Dashboards;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Manager.Controllers;

[Area("Manager")]
[Authorize(Policy = Permissions.Dashboards.Manager)]
public sealed class DashboardController(DashboardService dashboards) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await dashboards.GetManagerDashboardAsync(cancellationToken));
}
