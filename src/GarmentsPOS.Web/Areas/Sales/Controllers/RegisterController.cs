using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.Web.Areas.Sales.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Sales.Controllers;

/// <summary>Opening and closing the employee's own register session (POS-01).</summary>
[Area("Sales")]
[Route("Sales/Register")]
public sealed class RegisterController(CashRegisterService registers) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Sales.RegisterOperate)]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) => View(await PageAsync(null, null, [], cancellationToken));

    [HttpPost("open")]
    [Authorize(Policy = Permissions.Sales.RegisterOperate)]
    public async Task<IActionResult> Open([Bind(Prefix = "Open")] OpenRegisterInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.RegisterId is null || input.OpeningFloat is null)
        {
            return View(nameof(Index), await PageAsync(input, null, [input.RegisterId is null ? "Choose a register." : "Enter the cash in the drawer, or 0."], cancellationToken));
        }

        var result = await registers.OpenAsync(input.RegisterId.Value, input.OpeningFloat.Value, input.Notes, cancellationToken);
        if (result.IsFailure)
        {
            return View(nameof(Index), await PageAsync(input, null, Messages(result), cancellationToken));
        }

        this.ToastSuccess("Register opened.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("{id:int}/close")]
    [Authorize(Policy = Permissions.Sales.RegisterOperate)]
    public async Task<IActionResult> Close(int id, [Bind(Prefix = "Close")] CloseRegisterInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.CountedCash is null)
        {
            return View(nameof(Index), await PageAsync(null, input, ["Enter the cash you counted in the drawer."], cancellationToken));
        }

        var result = await registers.CloseAsync(id, input.Version, input.CountedCash.Value, input.Notes, null, cancellationToken);
        if (result.IsFailure)
        {
            return result.Errors[0].Code == "register.not_found" ? NotFound() : View(nameof(Index), await PageAsync(null, input, Messages(result), cancellationToken));
        }

        this.ToastSuccess("Register closed.");
        return RedirectToAction("Details", "RegisterSessions", new { id });
    }

    private async Task<RegisterPageViewModel> PageAsync(OpenRegisterInput? open, CloseRegisterInput? close, IReadOnlyList<string> errors, CancellationToken cancellationToken)
    {
        var session = await registers.MyOpenSessionAsync(cancellationToken);
        return new RegisterPageViewModel
        {
            Session = session,
            Registers = session is null ? await registers.RegistersAsync(cancellationToken) : [],
            Open = open ?? new OpenRegisterInput(),
            Close = close is null ? new CloseRegisterInput { Version = session?.Version ?? Guid.Empty } : new CloseRegisterInput
            {
                Version = session?.Version ?? close.Version, CountedCash = close.CountedCash, Notes = close.Notes,
            },
            Errors = errors,
        };
    }

    private static IReadOnlyList<string> Messages(Result result) => result.Errors.Select(e => e.Message).ToList();
}
