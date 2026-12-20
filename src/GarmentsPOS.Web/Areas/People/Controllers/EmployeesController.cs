using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Web.Areas.People.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.People.Controllers;

/// <summary>Employee records (PPL-03). Admin and Manager view; Admin manages.</summary>
[Area("People")]
[Route("People/Employees")]
public sealed class EmployeesController(EmployeeService employees) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Administration.EmployeesView)]
    public async Task<IActionResult> Index(string? q, EmploymentStatus? status, int? page, CancellationToken cancellationToken)
    {
        var query = new EmployeeQuery(q, status, page);
        return View(new EmployeeListViewModel(await employees.ListAsync(query, cancellationToken), query, Has(Permissions.Administration.EmployeesManage)));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = Permissions.Administration.EmployeesView)]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        await employees.GetDetailsAsync(id, cancellationToken) is { } employee
            ? View(new EmployeeDetailsViewModel(employee, Has(Permissions.Administration.EmployeesManage)))
            : NotFound();

    [HttpGet("new")]
    [Authorize(Policy = Permissions.Administration.EmployeesManage)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken) =>
        View("Form", new EmployeeFormViewModel { SuggestedCode = await employees.NextCodeAsync(cancellationToken) });

    [HttpPost("new")]
    [Authorize(Policy = Permissions.Administration.EmployeesManage)]
    public Task<IActionResult> Create(EmployeeFormViewModel model, CancellationToken cancellationToken) => SaveAsync(null, model, cancellationToken);

    [HttpGet("{id:int}/edit")]
    [Authorize(Policy = Permissions.Administration.EmployeesManage)]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken) =>
        await employees.GetForEditAsync(id, cancellationToken) is { } input
            ? View("Form", EmployeeFormViewModel.From(id, input))
            : NotFound();

    [HttpPost("{id:int}/edit")]
    [Authorize(Policy = Permissions.Administration.EmployeesManage)]
    public Task<IActionResult> Edit(int id, EmployeeFormViewModel model, CancellationToken cancellationToken) => SaveAsync(id, model, cancellationToken);

    [HttpPost("{id:int}/delete")]
    [Authorize(Policy = Permissions.Administration.EmployeesManage)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var result = await employees.DeleteAsync(id, cancellationToken);
        if (result.IsFailure)
        {
            if (result.Errors[0].Code == "employee.not_found")
            {
                return NotFound();
            }

            this.ToastError(result.Errors[0].Message);
            return RedirectToAction(nameof(Details), new { id });
        }

        this.ToastSuccess("The employee record was removed.");
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> SaveAsync(int? id, EmployeeFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Id = id;
        if (id is not null && await employees.GetForEditAsync(id.Value, cancellationToken) is { } current)
        {
            model.Code = current.Code; // fixed once created
        }

        if (!ModelState.IsValid)
        {
            return await FormAsync(model, cancellationToken);
        }

        var result = await employees.SaveAsync(id, model.ToInput(), cancellationToken);
        if (result.IsFailure)
        {
            if (result.Errors[0].Code == "employee.not_found")
            {
                return NotFound();
            }

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Message);
            }

            return await FormAsync(model, cancellationToken);
        }

        var locked = !EmploymentStatuses.CanSignIn(model.Status) ? " Any login linked to them can no longer sign in." : "";
        this.ToastSuccess((id is null ? $"Added {model.FullName.Trim()}." : $"Saved changes to {model.FullName.Trim()}.") + locked);
        return RedirectToAction(nameof(Details), new { id = result.Value });
    }

    private async Task<IActionResult> FormAsync(EmployeeFormViewModel model, CancellationToken cancellationToken)
    {
        if (model.IsNew)
        {
            model.SuggestedCode = await employees.NextCodeAsync(cancellationToken);
        }

        return View("Form", model);
    }

    private bool Has(string permission) => User.HasClaim(AppClaimTypes.Permission, permission);
}
