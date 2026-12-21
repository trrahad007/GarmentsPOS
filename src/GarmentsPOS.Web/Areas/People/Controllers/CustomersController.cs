using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.People.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.People.Controllers;

/// <summary>Customer records (PPL-02). Credit limits are guarded in <see cref="CustomerService"/>, not only by the form.</summary>
[Area("People")]
[Route("People/Customers")]
public sealed class CustomersController(CustomerService customers, CustomerAccountService accounts) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Parties.CustomersView)]
    public async Task<IActionResult> Index(string? q, ActiveFilter status, bool due, int? page, CancellationToken cancellationToken)
    {
        var query = new CustomerQuery(q, status, page, WithDue: due);
        var rows = await customers.ListAsync(query, cancellationToken);
        var dues = await accounts.DuesAsync(rows.Items.Select(r => r.Id).ToList(), cancellationToken);
        return View(new CustomerListViewModel(rows, query, Has(Permissions.Parties.CustomersManage), dues));
    }

    /// <summary>Active customers by name, code or phone, for the POS customer search (JSON).</summary>
    [HttpGet("lookup")]
    [Authorize(Policy = Permissions.Parties.CustomersView)]
    public async Task<IActionResult> Lookup(string? q, CancellationToken cancellationToken) =>
        Json(await customers.LookupAsync(q, cancellationToken));

    /// <summary>
    /// Adds a customer from the POS with a name and mobile number only (no credit). Answers like <see cref="Lookup"/>,
    /// or 400 with the first validation message (e.g. the number is already a customer's).
    /// </summary>
    [HttpPost("quick")]
    [Authorize(Policy = Permissions.Parties.CustomersManage)]
    public async Task<IActionResult> QuickAdd([FromBody] QuickCustomerDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var result = await customers.SaveAsync(null, new CustomerInput { Name = input.Name?.Trim() ?? string.Empty, Phone = input.Phone?.Trim() }, cancellationToken);
        if (result.IsFailure)
        {
            return BadRequest(new { code = result.Errors[0].Code, message = result.Errors[0].Message });
        }

        var saved = await customers.GetDetailsAsync(result.Value, cancellationToken);
        return Json(new CustomerLookup(saved!.Id, saved.Code, saved.Name, saved.Phone, saved.CreditLimit));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = Permissions.Parties.CustomersView)]
    public async Task<IActionResult> Details(int id, int? received, CancellationToken cancellationToken) =>
        await customers.GetDetailsAsync(id, cancellationToken) is { } customer
            ? View(new CustomerDetailsViewModel(customer, Has(Permissions.Parties.CustomersManage),
                await accounts.GetAccountAsync(id, cancellationToken), Has(Permissions.Sales.DuesCollect), received))
            : NotFound();

    [HttpGet("new")]
    [Authorize(Policy = Permissions.Parties.CustomersManage)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken) =>
        View("Form", new CustomerFormViewModel { SuggestedCode = await customers.NextCodeAsync(cancellationToken), CanEditCreditLimit = CanEditLimit });

    [HttpPost("new")]
    [Authorize(Policy = Permissions.Parties.CustomersManage)]
    public Task<IActionResult> Create(CustomerFormViewModel model, CancellationToken cancellationToken) => SaveAsync(null, model, cancellationToken);

    [HttpGet("{id:int}/edit")]
    [Authorize(Policy = Permissions.Parties.CustomersManage)]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        if (await customers.GetForEditAsync(id, cancellationToken) is not { } input)
        {
            return NotFound();
        }

        var model = CustomerFormViewModel.From(id, input);
        model.CanEditCreditLimit = CanEditLimit;
        return View("Form", model);
    }

    [HttpPost("{id:int}/edit")]
    [Authorize(Policy = Permissions.Parties.CustomersManage)]
    public Task<IActionResult> Edit(int id, CustomerFormViewModel model, CancellationToken cancellationToken) => SaveAsync(id, model, cancellationToken);

    [HttpPost("{id:int}/activate")]
    [Authorize(Policy = Permissions.Parties.CustomersManage)]
    public Task<IActionResult> Activate(int id, CancellationToken cancellationToken) => SetActiveAsync(id, true, cancellationToken);

    [HttpPost("{id:int}/deactivate")]
    [Authorize(Policy = Permissions.Parties.CustomersManage)]
    public Task<IActionResult> Deactivate(int id, CancellationToken cancellationToken) => SetActiveAsync(id, false, cancellationToken);

    [HttpPost("{id:int}/delete")]
    [Authorize(Policy = Permissions.Parties.CustomersManage)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var result = await customers.DeleteAsync(id, cancellationToken);
        if (result.IsFailure)
        {
            if (result.Errors[0].Code == "customer.not_found")
            {
                return NotFound();
            }

            this.ToastError(result.Errors[0].Message);
            return RedirectToAction(nameof(Details), new { id });
        }

        this.ToastSuccess("The customer was removed.");
        return RedirectToAction(nameof(Index));
    }

    private bool CanEditLimit => Has(Permissions.Parties.CustomersCreditLimitEdit);

    private async Task<IActionResult> SetActiveAsync(int id, bool active, CancellationToken cancellationToken)
    {
        if ((await customers.SetActiveAsync(id, active, cancellationToken)).IsFailure)
        {
            return NotFound();
        }

        this.ToastSuccess(active ? "Customer activated." : "Customer deactivated. They can't be chosen for new sales.");
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<IActionResult> SaveAsync(int? id, CustomerFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Id = id;
        model.CanEditCreditLimit = CanEditLimit;
        if (id is not null && await customers.GetForEditAsync(id.Value, cancellationToken) is { } current)
        {
            model.Code = current.Code; // fixed once created
            if (!CanEditLimit)
            {
                model.CreditLimit = current.CreditLimit; // the field is read-only for this user; the service checks again
            }
        }

        if (!ModelState.IsValid)
        {
            return await FormAsync(model, cancellationToken);
        }

        var result = await customers.SaveAsync(id, model.ToInput(), cancellationToken);
        if (result.IsFailure)
        {
            if (result.Errors[0].Code == "customer.not_found")
            {
                return NotFound();
            }

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Message);
            }

            return await FormAsync(model, cancellationToken);
        }

        this.ToastSuccess(id is null ? $"Added {model.Name.Trim()}." : $"Saved changes to {model.Name.Trim()}.");
        return RedirectToAction(nameof(Details), new { id = result.Value });
    }

    private async Task<IActionResult> FormAsync(CustomerFormViewModel model, CancellationToken cancellationToken)
    {
        if (model.IsNew)
        {
            model.SuggestedCode = await customers.NextCodeAsync(cancellationToken);
        }

        return View("Form", model);
    }

    private bool Has(string permission) => User.HasClaim(AppClaimTypes.Permission, permission);
}
