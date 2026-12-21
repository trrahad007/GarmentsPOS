using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Reports.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Reports.Controllers;

/// <summary>Employee sales and returns (RPT-05).</summary>
[Area("Reports")]
[Route("Reports/Employees")]
public sealed class EmployeesController(EmployeeSalesReportService reports) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Reports.Employees)]
    public async Task<IActionResult> Index(DateRangePreset? preset, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var query = new EmployeeSalesReportQuery(preset ?? DateRangePreset.ThisMonth, from, to);
        var result = await reports.GetAsync(query, cancellationToken);
        if (result.IsFailure && result.Errors[0].Code == ProfitAndLossErrors.Forbidden)
        {
            return Forbid();
        }

        return View(new EmployeeSalesReportViewModel(query, result.IsSuccess ? result.Value : null, result.IsSuccess ? [] : result.Errors.Select(e => e.Message).ToList()));
    }
}
