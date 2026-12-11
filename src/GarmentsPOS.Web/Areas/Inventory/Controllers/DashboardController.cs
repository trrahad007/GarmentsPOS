using GarmentsPOS.Application.Security;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Inventory.Controllers;

[Area("Inventory")]
[Authorize(Policy = Permissions.Dashboards.Inventory)]
public sealed class DashboardController : Controller
{
    [HttpGet]
    public IActionResult Index() => View();
}
