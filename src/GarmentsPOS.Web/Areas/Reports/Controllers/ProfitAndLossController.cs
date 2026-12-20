using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Reports.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Reports.Controllers;

/// <summary>Profit and loss (RPT-02) for a range of business dates.</summary>
[Area("Reports")]
[Route("Reports/ProfitAndLoss")]
public sealed class ProfitAndLossController(ProfitAndLossService reports) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Reports.Profit)]
    public async Task<IActionResult> Index(DateRangePreset? preset, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var query = new ProfitAndLossQuery(preset ?? DateRangePreset.ThisMonth, from, to);
        var result = await reports.GetAsync(query, cancellationToken);
        if (result.IsFailure && result.Errors[0].Code == ProfitAndLossErrors.Forbidden)
        {
            return Forbid();
        }

        return View(new ProfitAndLossViewModel(query, result.IsSuccess ? result.Value : null, result.IsSuccess ? [] : result.Errors.Select(e => e.Message).ToList()));
    }
}
