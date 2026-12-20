using GarmentsPOS.Application.Features.Administration;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Web.Areas.Administration.ViewModels;
using GarmentsPOS.Web.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Administration.Controllers;

/// <summary>The audit log (SYS-01): read-only. Managers see business records; administrators see everything.</summary>
[Area("Administration")]
[Route("Administration/Audit")]
[Authorize(Policy = AnyPermissionPolicies.Audit)]
public sealed class AuditController(AuditLogService audit) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? entity, string? entityId, AuditAction? action, string? user, DateOnly? from, DateOnly? to, int? page,
        CancellationToken cancellationToken)
    {
        var query = new AuditLogQuery(entity, entityId, action, user, from, to, page);
        return View(new AuditLogListViewModel(
            await audit.ListAsync(query, cancellationToken),
            query,
            await audit.EntityNamesAsync(cancellationToken),
            !AnyPermissionPolicies.Allows(User, Permissions.Administration.AuditViewAll)));
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Details(long id, CancellationToken cancellationToken) =>
        await audit.GetAsync(id, cancellationToken) is { } entry ? View(entry) : NotFound();
}
