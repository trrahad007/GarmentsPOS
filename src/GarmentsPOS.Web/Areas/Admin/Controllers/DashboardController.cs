using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Administration;
using GarmentsPOS.Application.Features.Dashboards;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Admin.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Policy = Permissions.Dashboards.Admin)]
public sealed class DashboardController(IAdminDashboardQueries queries, SalesSummaryService sales, AuditLogService audit) : Controller
{
    private const int RecentChanges = 8;

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var today = await sales.GetAsync(new SalesSummaryQuery(DateRangePreset.Today), cancellationToken); // fails without reports.sales: then no sales panel
        var changes = await audit.ListAsync(new AuditLogQuery(PageSize: RecentChanges), cancellationToken);
        return View(new AdminDashboardViewModel(await queries.GetAsync(cancellationToken), today.IsSuccess ? today.Value : null, changes.Items));
    }
}
