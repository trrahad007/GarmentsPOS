using GarmentsPOS.Application.Features.Dashboards;
using GarmentsPOS.Application.Features.SupplierPortal;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Supplier.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Supplier.Controllers;

[Area("Supplier")]
[Authorize(Policy = Permissions.Dashboards.Supplier)]
public sealed class DashboardController(DashboardService dashboards, SupplierPortalService portal, SupplierFinanceService finance) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(new SupplierDashboardViewModel(
            await dashboards.GetOwnSupplierProfileAsync(cancellationToken),
            await portal.SummaryAsync(cancellationToken),
            await finance.GetBalanceAsync(cancellationToken)));
}
