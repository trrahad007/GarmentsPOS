using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Reports.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Reports.Controllers;

/// <summary>Purchase and supplier report (RPT-03).</summary>
[Area("Reports")]
[Route("Reports/Purchasing")]
public sealed class PurchasingController(PurchasingReportService reports) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Reports.Purchasing)]
    public async Task<IActionResult> Index(DateRangePreset? preset, DateOnly? from, DateOnly? to, int? supplierId, CancellationToken cancellationToken)
    {
        var query = new PurchasingReportQuery(preset ?? DateRangePreset.ThisMonth, from, to, supplierId);
        var result = await reports.GetAsync(query, cancellationToken);
        if (result.IsFailure && result.Errors[0].Code == ProfitAndLossErrors.Forbidden)
        {
            return Forbid();
        }

        return View(new PurchasingReportViewModel(query, result.IsSuccess ? result.Value : null, result.IsSuccess ? [] : result.Errors.Select(e => e.Message).ToList()));
    }
}
