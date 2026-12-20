using GarmentsPOS.Application.Features.Administration;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Administration.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Administration.Controllers;

/// <summary>Business settings (SYS-03): shop details, pricing, register, returns and approval rules.</summary>
[Area("Administration")]
[Route("Administration/Settings")]
[Authorize(Policy = Permissions.Administration.SettingsBusiness)]
public sealed class SettingsController(SettingsService settings) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        await settings.GetAsync(cancellationToken) is { } current ? View(SettingsFormViewModel.From(current)) : NotFound();

    [HttpPost("")]
    public async Task<IActionResult> Index(SettingsFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await settings.SaveAsync(model.ToInput(), cancellationToken);
        if (result.IsFailure)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Message);
            }

            return View(model);
        }

        this.ToastSuccess("Settings saved. They apply from the next sale, return or approval.");
        return RedirectToAction(nameof(Index));
    }
}
