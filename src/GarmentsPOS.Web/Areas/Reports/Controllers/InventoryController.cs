using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Reports.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Reports.Controllers;

/// <summary>Inventory report (RPT-04): stock value now, movements and slow movers in a range.</summary>
[Area("Reports")]
[Route("Reports/Inventory")]
public sealed class InventoryController(InventoryReportService reports) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Reports.Inventory)]
    public async Task<IActionResult> Index(DateRangePreset? preset, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var query = new InventoryReportQuery(preset ?? DateRangePreset.Last30Days, from, to);
        var result = await reports.GetAsync(query, cancellationToken);
        if (result.IsFailure && result.Errors[0].Code == ProfitAndLossErrors.Forbidden)
        {
            return Forbid();
        }

        return View(new InventoryReportViewModel(query, result.IsSuccess ? result.Value : null, result.IsSuccess ? [] : result.Errors.Select(e => e.Message).ToList()));
    }
}
