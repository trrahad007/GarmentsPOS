using System.Security.Claims;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.Purchasing;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.Web.Areas.Purchasing.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Purchasing.Controllers;

[Area("Purchasing")]
[Route("Purchasing/Orders")]
public sealed class OrdersController(PurchaseOrderService orders, GoodsReceiptService receipts) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersView)]
    public async Task<IActionResult> Index(string? q, PurchaseOrderStatus? status, int? supplierId, DateOnly? from, DateOnly? to, int? page, CancellationToken cancellationToken)
    {
        var query = new PurchaseOrderQuery(q, status, supplierId, page, From: from, To: to);
        return View(new PurchaseOrderListViewModel(await orders.ListAsync(query, cancellationToken), query, Has(Permissions.Purchasing.PurchaseOrdersCreate)));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersView)]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        await orders.GetAsync(id, cancellationToken) is { } order
            ? View(new PurchaseOrderDetailsViewModel(
                order,
                Has(Permissions.Purchasing.PurchaseOrdersCreate),
                Has(Permissions.Purchasing.PurchaseOrdersApprove),
                Has(Permissions.Purchasing.PurchaseOrdersCancel),
                await orders.IsSelfApprovalBlockedAsync(cancellationToken),
                User.FindFirstValue(ClaimTypes.NameIdentifier),
                Has(Permissions.Purchasing.Receive),
                await receipts.ForOrderAsync(id, cancellationToken)))
            : NotFound();

    /// <summary>The order as an A4 document to send to the supplier (internal notes are left out).</summary>
    [HttpGet("{id:int}/print")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersView)]
    public async Task<IActionResult> Print(int id, bool auto, CancellationToken cancellationToken) =>
        await orders.GetAsync(id, cancellationToken) is { } order ? View(new PurchaseOrderPrintViewModel(order, auto)) : NotFound();

    [HttpGet("new")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersCreate)]
    public Task<IActionResult> Create(int? supplierId, CancellationToken cancellationToken) =>
        FormAsync(new PurchaseOrderFormViewModel { SupplierId = supplierId }, cancellationToken);

    [HttpPost("new")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersCreate)]
    public Task<IActionResult> Create(PurchaseOrderFormViewModel model, CancellationToken cancellationToken) => SaveAsync(null, model, cancellationToken);

    [HttpGet("{id:int}/edit")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersCreate)]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var order = await orders.GetAsync(id, cancellationToken);
        if (order is null || await orders.GetForEditAsync(id, cancellationToken) is not { } input)
        {
            return NotFound();
        }

        if (!PurchaseOrderStatuses.IsEditable(order.Status))
        {
            this.ToastError($"{order.PoNumber} is {PurchaseOrderService.Describe(order.Status)} and can no longer be edited.");
            return RedirectToAction(nameof(Details), new { id });
        }

        return await FormAsync(PurchaseOrderFormViewModel.From(id, order.PoNumber, input), cancellationToken);
    }

    [HttpPost("{id:int}/edit")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersCreate)]
    public Task<IActionResult> Edit(int id, PurchaseOrderFormViewModel model, CancellationToken cancellationToken) => SaveAsync(id, model, cancellationToken);

    [HttpPost("{id:int}/submit")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersCreate)]
    public async Task<IActionResult> Submit(int id, Guid version, CancellationToken cancellationToken)
    {
        var result = await orders.SubmitAsync(id, version, cancellationToken);
        if (result.IsFailure)
        {
            if (result.Errors[0].Code == "po.not_found")
            {
                return NotFound();
            }

            this.ToastError(result.Errors[0].Message);
        }
        else
        {
            this.ToastSuccess("Submitted for approval.");
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersApprove)]
    public async Task<IActionResult> Approve(int id, Guid version, string? reason, CancellationToken cancellationToken) =>
        Decided(id, await orders.ApproveAsync(id, version, reason, cancellationToken), "Approved. The supplier can now see the order.");

    [HttpPost("{id:int}/reject")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersApprove)]
    public async Task<IActionResult> Reject(int id, Guid version, string? reason, CancellationToken cancellationToken) =>
        Decided(id, await orders.RejectAsync(id, version, reason, cancellationToken), "Rejected. The creator has been told why.");

    [HttpPost("{id:int}/cancel")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersCancel)]
    public async Task<IActionResult> Cancel(int id, Guid version, string? reason, CancellationToken cancellationToken) =>
        Decided(id, await orders.CancelAsync(id, version, reason, cancellationToken), "Order cancelled.");

    [HttpPost("{id:int}/close")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersCancel)]
    public async Task<IActionResult> ShortClose(int id, Guid version, string? reason, CancellationToken cancellationToken) =>
        Decided(id, await orders.ShortCloseAsync(id, version, reason, cancellationToken), "Order closed. The remaining quantities won't be delivered.");

    /// <summary>A product's orderable variants, for the order form's "Add product" button.</summary>
    [HttpGet("variants")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersCreate)]
    public async Task<IActionResult> Variants(int productId, CancellationToken cancellationToken) =>
        Json(await orders.OrderableVariantsAsync(productId, cancellationToken));

    private async Task<IActionResult> SaveAsync(int? id, PurchaseOrderFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Id = id;
        if (!ModelState.IsValid)
        {
            return await FormAsync(model, cancellationToken);
        }

        var result = await orders.SaveDraftAsync(id, model.ToInput(), cancellationToken);
        if (result.IsFailure)
        {
            if (result.Errors[0].Code == "po.not_found")
            {
                return NotFound();
            }

            AddErrors(result);
            return await FormAsync(model, cancellationToken);
        }

        this.ToastSuccess(id is null ? "Draft purchase order saved. Submit it when it's complete." : "Draft saved.");
        return RedirectToAction(nameof(Details), new { id = result.Value });
    }

    private async Task<IActionResult> FormAsync(PurchaseOrderFormViewModel model, CancellationToken cancellationToken)
    {
        int? currentSupplier = null, currentWarehouse = null;
        if (model.Id is { } id && await orders.GetAsync(id, cancellationToken) is { } current)
        {
            model.PoNumber = current.PoNumber;
            (currentSupplier, currentWarehouse) = (current.SupplierId, current.WarehouseId);
        }

        model.Options = await orders.FormOptionsAsync(currentSupplier, currentWarehouse, cancellationToken);
        model.Variants = await orders.DescribeVariantsAsync(model.Lines.Select(l => l.VariantId).ToList(), cancellationToken);
        return View("Form", model);
    }

    private IActionResult Decided(int id, Result result, string success)
    {
        if (result.IsFailure)
        {
            if (result.Errors[0].Code == "po.not_found")
            {
                return NotFound();
            }

            this.ToastError(result.Errors[0].Message);
        }
        else
        {
            this.ToastSuccess(success);
        }

        return RedirectToAction(nameof(Details), new { id });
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
