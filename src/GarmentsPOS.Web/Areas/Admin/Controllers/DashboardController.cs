using GarmentsPOS.Application.Security;
using GarmentsPOS.Application.Features.Dashboards;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Policy = Permissions.Dashboards.Admin)]
public sealed class DashboardController(IAdminDashboardQueries queries) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await queries.GetAsync(cancellationToken));
}
