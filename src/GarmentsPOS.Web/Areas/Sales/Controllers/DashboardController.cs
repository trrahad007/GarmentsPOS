using GarmentsPOS.Application.Security;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Sales.Controllers;

[Area("Sales")]
[Authorize(Policy = Permissions.Dashboards.Sales)]
public sealed class DashboardController : Controller
{
    [HttpGet]
    public IActionResult Index() => View();
}
