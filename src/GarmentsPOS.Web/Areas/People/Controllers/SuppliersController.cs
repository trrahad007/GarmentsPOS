using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.People.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.People.Controllers;

[Area("People")]
[Route("People/Suppliers")]
public sealed class SuppliersController(SupplierService suppliers, SupplierAccountService accounts) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Parties.SuppliersView)]
    public async Task<IActionResult> Index(string? q, ActiveFilter status, bool owed, int? page, CancellationToken cancellationToken)
    {
        var seesBalances = Has(Permissions.Finance.BalancesView);
        var query = new SupplierQuery(q, status, page, Owed: owed && seesBalances);
        var rows = await suppliers.ListAsync(query, cancellationToken);
        return View(new SupplierListViewModel(rows, query, Has(Permissions.Parties.SuppliersManage),
            await accounts.PayablesAsync(rows.Items.Select(r => r.Id).ToList(), cancellationToken), seesBalances));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = Permissions.Parties.SuppliersView)]
    public async Task<IActionResult> Details(int id, int? paid, CancellationToken cancellationToken) =>
        await suppliers.GetDetailsAsync(id, cancellationToken) is { } supplier
            ? View(new SupplierDetailsViewModel(supplier, Has(Permissions.Parties.SuppliersManage),
                await accounts.GetAccountAsync(id, cancellationToken), Has(Permissions.Finance.SupplierPaymentsCreate), paid))
            : NotFound();

    [HttpGet("new")]
    [Authorize(Policy = Permissions.Parties.SuppliersManage)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken) =>
        View("Form", new SupplierFormViewModel { SuggestedCode = await suppliers.NextCodeAsync(cancellationToken) });

    [HttpPost("new")]
    [Authorize(Policy = Permissions.Parties.SuppliersManage)]
    public Task<IActionResult> Create(SupplierFormViewModel model, CancellationToken cancellationToken) => SaveAsync(null, model, cancellationToken);

    [HttpGet("{id:int}/edit")]
    [Authorize(Policy = Permissions.Parties.SuppliersManage)]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken) =>
        await suppliers.GetForEditAsync(id, cancellationToken) is { } input
            ? View("Form", SupplierFormViewModel.From(id, input))
            : NotFound();

    [HttpPost("{id:int}/edit")]
    [Authorize(Policy = Permissions.Parties.SuppliersManage)]
    public Task<IActionResult> Edit(int id, SupplierFormViewModel model, CancellationToken cancellationToken) => SaveAsync(id, model, cancellationToken);

    [HttpPost("{id:int}/activate")]
    [Authorize(Policy = Permissions.Parties.SuppliersManage)]
    public Task<IActionResult> Activate(int id, CancellationToken cancellationToken) => SetActiveAsync(id, true, cancellationToken);

    [HttpPost("{id:int}/deactivate")]
    [Authorize(Policy = Permissions.Parties.SuppliersManage)]
    public Task<IActionResult> Deactivate(int id, CancellationToken cancellationToken) => SetActiveAsync(id, false, cancellationToken);

    [HttpPost("{id:int}/delete")]
    [Authorize(Policy = Permissions.Parties.SuppliersManage)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var result = await suppliers.DeleteAsync(id, cancellationToken);
        if (result.IsFailure)
        {
            if (result.Errors[0].Code == "supplier.not_found")
            {
                return NotFound();
            }

            this.ToastError(result.Errors[0].Message);
            return RedirectToAction(nameof(Details), new { id });
        }

        this.ToastSuccess("The supplier was removed.");
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> SetActiveAsync(int id, bool active, CancellationToken cancellationToken)
    {
        var result = await suppliers.SetActiveAsync(id, active, cancellationToken);
        if (result.IsFailure)
        {
            return NotFound();
        }

        this.ToastSuccess(active ? "Supplier activated. Its portal logins can sign in again." : "Supplier deactivated. Its portal logins are locked out.");
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<IActionResult> SaveAsync(int? id, SupplierFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Id = id;
        if (id is not null && await suppliers.GetForEditAsync(id.Value, cancellationToken) is { } current)
        {
            model.Code = current.Code; // fixed once created
        }

        if (!ModelState.IsValid)
        {
            return await FormAsync(model, cancellationToken);
        }

        var result = await suppliers.SaveAsync(id, model.ToInput(), cancellationToken);
        if (result.IsFailure)
        {
            if (result.Errors[0].Code == "supplier.not_found")
            {
                return NotFound();
            }

            AddErrors(result);
            return await FormAsync(model, cancellationToken);
        }

        this.ToastSuccess(id is null ? $"Added {model.Name.Trim()}." : $"Saved changes to {model.Name.Trim()}.");
        return RedirectToAction(nameof(Details), new { id = result.Value });
    }

    private async Task<IActionResult> FormAsync(SupplierFormViewModel model, CancellationToken cancellationToken)
    {
        if (model.IsNew)
        {
            model.SuggestedCode = await suppliers.NextCodeAsync(cancellationToken);
        }

        return View("Form", model);
    }

    private void AddErrors(Result result)
    {
        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(string.Empty, error.Message);
        }
    }

    private bool Has(string permission) => User.HasClaim(AppClaimTypes.Permission, permission);
}
