using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Sales.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Sales.Controllers;

/// <summary>Sales employee dashboard (DSH-04): own sales today and this week, register, latest invoices.</summary>
[Area("Sales")]
[Authorize(Policy = Permissions.Dashboards.Sales)]
public sealed class DashboardController(SalesSummaryService sales, CashRegisterService registers, SaleQueryService invoices) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var today = await sales.GetAsync(new SalesSummaryQuery(DateRangePreset.Today), cancellationToken);
        var week = await sales.GetAsync(new SalesSummaryQuery(DateRangePreset.Last7Days), cancellationToken);
        return View(new SalesDashboardViewModel(
            today.IsSuccess ? today.Value : null,
            week.IsSuccess ? week.Value : null,
            User.HasClaim(AppClaimTypes.Permission, Permissions.Sales.RegisterOperate) ? await registers.MyOpenSessionAsync(cancellationToken) : null,
            User.HasClaim(AppClaimTypes.Permission, Permissions.Sales.RegisterOperate),
            await invoices.ListAsync(new SaleQuery(PageSize: 5), cancellationToken)));
    }
}
