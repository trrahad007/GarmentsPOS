using GarmentsPOS.Application.Common.Exports;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Reports.Exports;
using GarmentsPOS.Web.Areas.Reports.ViewModels;
using GarmentsPOS.Web.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Reports.Controllers;

/// <summary>Daily and monthly sales report (RPT-01). Salespeople with <c>reports.sales.own</c> see their own sales only.</summary>
[Area("Reports")]
[Route("Reports/Sales")]
public sealed class SalesController(SalesSummaryService sales) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = AnyPermissionPolicies.SalesReports)]
    public async Task<IActionResult> Index(DateRangePreset? preset, DateOnly? from, DateOnly? to, SalesGrouping? group, CancellationToken cancellationToken)
    {
        var query = new SalesSummaryQuery(preset ?? DateRangePreset.ThisMonth, from, to);
        var result = await sales.GetAsync(query, cancellationToken);
        if (result.IsFailure && result.Errors[0].Code == "report.forbidden")
        {
            return Forbid();
        }

        var all = User.HasClaim(AppClaimTypes.Permission, Permissions.Reports.Sales);
        return View(new SalesReportViewModel(query, group ?? SalesGrouping.Day, result.IsSuccess ? result.Value : null,
            result.IsSuccess ? [] : result.Errors.Select(e => e.Message).ToList(), !all, User.HasClaim(AppClaimTypes.Permission, Permissions.Reports.Profit)));
    }

    /// <summary>The same report as an Excel file (RPT-06); hidden columns stay hidden. A bad range goes back to the page.</summary>
    [HttpGet("export")]
    [Authorize(Policy = AnyPermissionPolicies.SalesReports)]
    [Authorize(Policy = Permissions.Reports.Export)]
    public async Task<IActionResult> Export(DateRangePreset? preset, DateOnly? from, DateOnly? to, [FromServices] ISpreadsheetWriter writer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var result = await sales.GetAsync(new SalesSummaryQuery(preset ?? DateRangePreset.ThisMonth, from, to), cancellationToken);
        if (result.IsFailure)
        {
            return result.Errors[0].Code == "report.forbidden" ? Forbid() : RedirectToAction(nameof(Index), new { preset, from, to });
        }

        return File(writer.Write(ReportSpreadsheets.Sales(result.Value, !User.HasClaim(AppClaimTypes.Permission, Permissions.Reports.Sales), User.HasClaim(AppClaimTypes.Permission, Permissions.Reports.Profit))), ISpreadsheetWriter.ContentType, ReportSpreadsheets.FileName("sales-report", result.Value.Range));
    }
}
