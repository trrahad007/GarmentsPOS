using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.Administration;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Administration.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Administration.Controllers;

/// <summary>Payment methods and cash registers (SYS-03b).</summary>
[Area("Administration")]
[Route("Administration/Till")]
[Authorize(Policy = Permissions.Administration.SettingsBusiness)]
public sealed class TillSetupController(TillSetupService till) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(new TillSetupViewModel(await till.PaymentMethodsAsync(cancellationToken), await till.RegistersAsync(cancellationToken)));

    [HttpGet("methods/new")]
    public IActionResult NewMethod() => View("MethodForm", new PaymentMethodFormViewModel());

    [HttpPost("methods/new")]
    public Task<IActionResult> NewMethod(PaymentMethodFormViewModel model, CancellationToken cancellationToken) => SaveMethodAsync(null, model, cancellationToken);

    [HttpGet("methods/{id:int}")]
    public async Task<IActionResult> EditMethod(int id, CancellationToken cancellationToken) =>
        await till.PaymentMethodAsync(id, cancellationToken) is { } m ? View("MethodForm", PaymentMethodFormViewModel.From(m)) : NotFound();

    [HttpPost("methods/{id:int}")]
    public Task<IActionResult> EditMethod(int id, PaymentMethodFormViewModel model, CancellationToken cancellationToken) => SaveMethodAsync(id, model, cancellationToken);

    [HttpGet("registers/new")]
    public async Task<IActionResult> NewRegister(CancellationToken cancellationToken) =>
        View("RegisterForm", new RegisterFormViewModel { Warehouses = await till.SellableWarehousesAsync(cancellationToken) });

    [HttpPost("registers/new")]
    public Task<IActionResult> NewRegister(RegisterFormViewModel model, CancellationToken cancellationToken) => SaveRegisterAsync(null, model, cancellationToken);

    [HttpGet("registers/{id:int}")]
    public async Task<IActionResult> EditRegister(int id, CancellationToken cancellationToken)
    {
        if (await till.RegisterAsync(id, cancellationToken) is not { } r)
        {
            return NotFound();
        }

        var model = RegisterFormViewModel.From(r);
        model.Warehouses = await till.SellableWarehousesAsync(cancellationToken);
        return View("RegisterForm", model);
    }

    [HttpPost("registers/{id:int}")]
    public Task<IActionResult> EditRegister(int id, RegisterFormViewModel model, CancellationToken cancellationToken) => SaveRegisterAsync(id, model, cancellationToken);

    private async Task<IActionResult> SaveMethodAsync(int? id, PaymentMethodFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Id = id;
        if (id is { } existing)
        {
            if (await till.PaymentMethodAsync(existing, cancellationToken) is not { } current)
            {
                return NotFound();
            }

            model.Code = current.Code;
            model.IsCash = current.IsCash;
        }

        if (!ModelState.IsValid)
        {
            return View("MethodForm", model);
        }

        var result = await till.SavePaymentMethodAsync(id, model.ToInput(), cancellationToken);
        if (result.IsFailure)
        {
            AddErrors(result);
            return View("MethodForm", model);
        }

        this.ToastSuccess($"Saved {model.Name.Trim()}.");
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> SaveRegisterAsync(int? id, RegisterFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Id = id;
        if (id is { } existing && await till.RegisterAsync(existing, cancellationToken) is null)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            var result = await till.SaveRegisterAsync(id, model.ToInput(), cancellationToken);
            if (result.IsSuccess)
            {
                this.ToastSuccess($"Saved {model.Name.Trim()}.");
                return RedirectToAction(nameof(Index));
            }

            AddErrors(result);
        }

        model.Warehouses = await till.SellableWarehousesAsync(cancellationToken);
        return View("RegisterForm", model);
    }

    private void AddErrors(Result result)
    {
        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(string.Empty, error.Message);
        }
    }
}
