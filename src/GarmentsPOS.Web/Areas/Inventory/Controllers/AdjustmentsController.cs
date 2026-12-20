using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Web.Areas.Inventory.ViewModels;
using GarmentsPOS.Web.Authorization;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Inventory.Controllers;

/// <summary>Stock adjustments (INV-05): request a correction, then someone else approves or rejects it.</summary>
[Area("Inventory")]
[Route("Inventory/Adjustments")]
public sealed class AdjustmentsController(StockAdjustmentService adjustments) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = AnyPermissionPolicies.StockAdjustments)]
    public async Task<IActionResult> Index(StockAdjustmentStatus? status, int? page, CancellationToken cancellationToken)
    {
        var query = new StockAdjustmentQuery(status, page);
        return View(new StockAdjustmentListViewModel(await adjustments.ListAsync(query, cancellationToken), query,
            User.HasClaim(AppClaimTypes.Permission, Permissions.Inventory.AdjustRequest)));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = AnyPermissionPolicies.StockAdjustments)]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        await adjustments.GetAsync(id, cancellationToken) is { } a ? View(new StockAdjustmentDetailsViewModel(a)) : NotFound();

    [HttpGet("new")]
    [Authorize(Policy = Permissions.Inventory.AdjustRequest)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        var form = await adjustments.GetFormAsync(cancellationToken);
        return form is null ? Forbid() : View(new StockAdjustmentFormViewModel { Form = form, WarehouseId = form.DefaultWarehouseId });
    }

    [HttpPost("new")]
    [Authorize(Policy = Permissions.Inventory.AdjustRequest)]
    public async Task<IActionResult> Create(StockAdjustmentFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        var result = await adjustments.CreateAsync(model.ToRequest(), cancellationToken);
        if (result.IsSuccess)
        {
            this.ToastSuccess("Adjustment requested. Stock changes once someone else approves it.");
            return RedirectToAction(nameof(Details), new { id = result.Value });
        }

        model.Form = await adjustments.GetFormAsync(cancellationToken);
        if (model.Form is null)
        {
            return Forbid();
        }

        model.Errors.AddRange(result.Errors.Select(e => e.Message));
        return View(model);
    }

    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = Permissions.Inventory.AdjustApprove)]
    public async Task<IActionResult> Approve(int id, Guid version, CancellationToken cancellationToken) =>
        await AfterAsync(id, await adjustments.ApproveAsync(id, version, cancellationToken), "Adjustment approved and stock updated.", null, cancellationToken);

    [HttpPost("{id:int}/reject")]
    [Authorize(Policy = Permissions.Inventory.AdjustApprove)]
    public async Task<IActionResult> Reject(int id, Guid version, string? note, CancellationToken cancellationToken) =>
        await AfterAsync(id, await adjustments.RejectAsync(id, version, note, cancellationToken), "Adjustment rejected.", note, cancellationToken);

    private async Task<IActionResult> AfterAsync(int id, Application.Common.Results.Result result, string success, string? note, CancellationToken cancellationToken)
    {
        if (result.IsSuccess)
        {
            this.ToastSuccess(success);
            return RedirectToAction(nameof(Details), new { id });
        }

        if (result.Errors[0].Code == StockAdjustmentErrors.NotFound || await adjustments.GetAsync(id, cancellationToken) is not { } details)
        {
            return NotFound();
        }

        var model = new StockAdjustmentDetailsViewModel(details) { RejectionNote = note };
        model.Errors.AddRange(result.Errors.Select(e => e.Message));
        return View(nameof(Details), model);
    }
}
