using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.Web.Areas.Sales.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Sales.Controllers;

/// <summary>Register sessions: the managers' list, one session's details, and force-closing a forgotten session.</summary>
[Area("Sales")]
[Route("Sales/Register/Sessions")]
public sealed class RegisterSessionsController(CashRegisterService registers) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Sales.RegisterViewAll)]
    public async Task<IActionResult> Index(CashRegisterSessionStatus? status, DateOnly? from, DateOnly? to, int? page, CancellationToken cancellationToken)
    {
        var query = new RegisterSessionQuery(status, from, to, page);
        return View(new RegisterSessionListViewModel(await registers.ListAsync(query, cancellationToken), query));
    }

    /// <summary>One session: its opener, or anyone who may see all sessions (the service decides; others get 404).</summary>
    [HttpGet("{id:int}")]
    [Authorize]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken)
    {
        if (!Has(Permissions.Sales.RegisterOperate) && !Has(Permissions.Sales.RegisterViewAll))
        {
            return Forbid();
        }

        return await registers.GetAsync(id, cancellationToken) is { } session
            ? View(new RegisterSessionDetailsViewModel(session, Has(Permissions.Sales.RegisterViewAll), []))
            : NotFound();
    }

    /// <summary>A manager closes someone else's open session (e.g. a shift that ended without closing), with a reason.</summary>
    [HttpPost("{id:int}/force-close")]
    [Authorize(Policy = Permissions.Sales.RegisterViewAll)]
    public async Task<IActionResult> ForceClose(int id, [Bind(Prefix = "Close")] CloseRegisterInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var result = input.CountedCash is null
            ? Result.Fail("register.amount", "Enter the cash counted in the drawer.")
            : await registers.CloseAsync(id, input.Version, input.CountedCash.Value, input.Notes, input.Reason, cancellationToken);
        if (result.IsSuccess)
        {
            this.ToastSuccess("Session closed.");
            return RedirectToAction(nameof(Details), new { id });
        }

        if (result.Errors[0].Code == "register.not_found" || await registers.GetAsync(id, cancellationToken) is not { } session)
        {
            return NotFound();
        }

        return View(nameof(Details), new RegisterSessionDetailsViewModel(session, true, Messages(result)));
    }

    private static IReadOnlyList<string> Messages(Result result) => result.Errors.Select(e => e.Message).ToList();

    private bool Has(string permission) => User.HasClaim(AppClaimTypes.Permission, permission);
}
