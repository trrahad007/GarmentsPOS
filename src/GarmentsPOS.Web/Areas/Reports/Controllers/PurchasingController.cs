using GarmentsPOS.Application.Common.Exports;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Reports.Exports;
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

    /// <summary>The same report as an Excel file (RPT-06); hidden columns stay hidden. A bad range goes back to the page.</summary>
    [HttpGet("export")]
    [Authorize(Policy = Permissions.Reports.Purchasing)]
    [Authorize(Policy = Permissions.Reports.Export)]
    public async Task<IActionResult> Export(DateRangePreset? preset, DateOnly? from, DateOnly? to, int? supplierId, [FromServices] ISpreadsheetWriter writer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var result = await reports.GetAsync(new PurchasingReportQuery(preset ?? DateRangePreset.ThisMonth, from, to, supplierId), cancellationToken);
        if (result.IsFailure)
        {
            return result.Errors[0].Code == "report.forbidden" ? Forbid() : RedirectToAction(nameof(Index), new { preset, from, to });
        }

        return File(writer.Write(ReportSpreadsheets.Purchasing(result.Value)), ISpreadsheetWriter.ContentType, ReportSpreadsheets.FileName("purchasing-report", result.Value.Range));
    }
}
