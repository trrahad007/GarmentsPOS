using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Catalog.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Catalog.Controllers;

/// <summary>Catalog setup: item groups, categories, brands, sizes and colours.</summary>
[Area("Catalog")]
[Route("Catalog/Setup")]
public sealed class SetupController(CatalogSetupService catalog) : Controller
{
    [HttpGet("")]
    [HttpGet("{kind}")]
    [Authorize(Policy = Permissions.Catalog.View)]
    public async Task<IActionResult> Index(string? kind, string? q, int? page, CancellationToken cancellationToken)
    {
        if (!TryKind(kind ?? "item-groups", out var lookup))
        {
            return NotFound();
        }

        var rows = await catalog.ListAsync(new LookupQuery(lookup, q, IncludeInactive: true, page), cancellationToken);
        var canManage = User.HasClaim(AppClaimTypes.Permission, Permissions.Catalog.Manage);
        return View(new LookupListViewModel(lookup, rows, q, canManage));
    }

    [HttpGet("{kind}/new")]
    [Authorize(Policy = Permissions.Catalog.Manage)]
    public async Task<IActionResult> Create(string kind, int? itemGroupId, CancellationToken cancellationToken)
    {
        if (!TryKind(kind, out var lookup))
        {
            return NotFound();
        }

        var model = new LookupFormViewModel { Kind = lookup, ItemGroupId = itemGroupId };
        return await FormAsync(model, cancellationToken);
    }

    [HttpPost("{kind}/new")]
    [Authorize(Policy = Permissions.Catalog.Manage)]
    public Task<IActionResult> Create(string kind, LookupFormViewModel model, CancellationToken cancellationToken) =>
        SaveAsync(kind, null, model, cancellationToken);

    [HttpGet("{kind}/{id:int}/edit")]
    [Authorize(Policy = Permissions.Catalog.Manage)]
    public async Task<IActionResult> Edit(string kind, int id, CancellationToken cancellationToken)
    {
        if (!TryKind(kind, out var lookup) || await catalog.GetAsync(lookup, id, cancellationToken) is not { } input)
        {
            return NotFound();
        }

        return await FormAsync(LookupFormViewModel.From(lookup, id, input), cancellationToken);
    }

    [HttpPost("{kind}/{id:int}/edit")]
    [Authorize(Policy = Permissions.Catalog.Manage)]
    public Task<IActionResult> Edit(string kind, int id, LookupFormViewModel model, CancellationToken cancellationToken) =>
        SaveAsync(kind, id, model, cancellationToken);

    [HttpPost("{kind}/{id:int}/delete")]
    [Authorize(Policy = Permissions.Catalog.Manage)]
    public async Task<IActionResult> Delete(string kind, int id, CancellationToken cancellationToken)
    {
        if (!TryKind(kind, out var lookup))
        {
            return NotFound();
        }

        var result = await catalog.DeleteAsync(lookup, id, cancellationToken);
        if (result.IsSuccess)
        {
            this.ToastSuccess($"The {CatalogSetupService.Singular(lookup)} was removed.");
        }
        else
        {
            this.ToastError(result.Errors[0].Message);
        }

        return RedirectToAction(nameof(Index), new { kind });
    }

    private async Task<IActionResult> SaveAsync(string kind, int? id, LookupFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!TryKind(kind, out var lookup))
        {
            return NotFound();
        }

        model.Kind = lookup;
        model.Id = id;
        if (!ModelState.IsValid)
        {
            return await FormAsync(model, cancellationToken);
        }

        var result = await catalog.SaveAsync(lookup, id, model.ToInput(), cancellationToken);
        if (result.IsFailure)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Message);
            }

            return await FormAsync(model, cancellationToken);
        }

        this.ToastSuccess(id is null
            ? $"Added the {CatalogSetupService.Singular(lookup)} “{model.Name.Trim()}”."
            : $"Saved changes to “{model.Name.Trim()}”.");
        return RedirectToAction(nameof(Index), new { kind });
    }

    private async Task<IActionResult> FormAsync(LookupFormViewModel model, CancellationToken cancellationToken)
    {
        if (model.Kind == LookupKind.Categories)
        {
            model.ItemGroups = await catalog.ItemGroupOptionsAsync(model.ItemGroupId, cancellationToken);
        }

        return View("Form", model);
    }

    private static bool TryKind(string? slug, out LookupKind kind) => LookupKinds.TryParse(slug, out kind);
}
