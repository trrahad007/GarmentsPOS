using GarmentsPOS.Application.Features.Administration;
using GarmentsPOS.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Administration.Controllers;

/// <summary>The ledger health check (SYS-03): stock balances against the ledger, paid amounts against payments.</summary>
[Area("Administration")]
[Route("Administration/Health")]
[Authorize(Policy = Permissions.Administration.SystemHealth)]
public sealed class HealthController(HealthCheckService health) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        await health.RunAsync(cancellationToken) is { } report ? View(report) : NotFound();
}
