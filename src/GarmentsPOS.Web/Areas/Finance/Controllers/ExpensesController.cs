using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Web.Areas.Finance.ViewModels;
using GarmentsPOS.Web.Authorization;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Finance.Controllers;

/// <summary>Expenses (FIN-04): recording what the shop spends, voiding mistakes, and expense categories.</summary>
[Area("Finance")]
[Route("Finance/Expenses")]
public sealed class ExpensesController(ExpenseService expenses) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = AnyPermissionPolicies.Expenses)]
    public async Task<IActionResult> Index(DateOnly? from, DateOnly? to, int? categoryId, ExpenseStatus? status, int? page, CancellationToken cancellationToken)
    {
        var query = new ExpenseQuery(from, to, categoryId, status, page);
        return View(new ExpenseListViewModel(await expenses.ListAsync(query, cancellationToken), query,
            await expenses.CategoriesForFilterAsync(cancellationToken), User.HasClaim(AppClaimTypes.Permission, Permissions.Finance.ExpensesManage)));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = AnyPermissionPolicies.Expenses)]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        await expenses.GetAsync(id, cancellationToken) is { } e ? View(new ExpenseDetailsViewModel(e)) : NotFound();

    [HttpGet("new")]
    [Authorize(Policy = Permissions.Finance.ExpensesManage)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        var form = await expenses.GetFormAsync(cancellationToken);
        return form is null ? Forbid() : View(new ExpenseFormViewModel { Form = form, ExpenseDate = form.Today });
    }

    [HttpPost("new")]
    [Authorize(Policy = Permissions.Finance.ExpensesManage)]
    public async Task<IActionResult> Create(ExpenseFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        var result = await expenses.CreateAsync(model.ToRequest(), cancellationToken);
        if (result.IsSuccess)
        {
            this.ToastSuccess("Expense recorded.");
            return RedirectToAction(nameof(Details), new { id = result.Value });
        }

        model.Form = await expenses.GetFormAsync(cancellationToken);
        if (model.Form is null)
        {
            return Forbid();
        }

        model.Errors.AddRange(result.Errors.Select(e => e.Message));
        return View(model);
    }

    [HttpPost("{id:int}/void")]
    [Authorize(Policy = Permissions.Finance.ExpensesManage)]
    public async Task<IActionResult> Void(int id, Guid version, string? reason, CancellationToken cancellationToken)
    {
        var result = await expenses.VoidAsync(id, version, reason, cancellationToken);
        if (result.IsSuccess)
        {
            this.ToastSuccess("Expense voided.");
            return RedirectToAction(nameof(Details), new { id });
        }

        if (result.Errors[0].Code == ExpenseErrors.NotFound || await expenses.GetAsync(id, cancellationToken) is not { } details)
        {
            return NotFound();
        }

        var model = new ExpenseDetailsViewModel(details) { VoidReason = reason };
        model.Errors.AddRange(result.Errors.Select(e => e.Message));
        return View(nameof(Details), model);
    }

    [HttpGet("categories")]
    [Authorize(Policy = Permissions.Finance.ExpensesManage)]
    public async Task<IActionResult> Categories(CancellationToken cancellationToken) =>
        View(new ExpenseCategoriesViewModel(await expenses.ListCategoriesAsync(cancellationToken), [], null));

    [HttpPost("categories")]
    [Authorize(Policy = Permissions.Finance.ExpensesManage)]
    public async Task<IActionResult> SaveCategory(int? id, string? name, bool isActive, CancellationToken cancellationToken)
    {
        var result = await expenses.SaveCategoryAsync(id, name, id is null || isActive, cancellationToken);
        if (result.IsSuccess)
        {
            this.ToastSuccess(id is null ? "Category added." : "Category saved.");
            return RedirectToAction(nameof(Categories));
        }

        if (result.Errors[0].Code == ExpenseErrors.NotFound)
        {
            return NotFound();
        }

        return View(nameof(Categories), new ExpenseCategoriesViewModel(await expenses.ListCategoriesAsync(cancellationToken),
            result.Errors.Select(e => e.Message).ToList(), id is null ? name : null));
    }
}
