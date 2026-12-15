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
public sealed class OrdersController(PurchaseOrderService orders) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersView)]
    public async Task<IActionResult> Index(string? q, PurchaseOrderStatus? status, int? supplierId, int? page, CancellationToken cancellationToken)
    {
        var query = new PurchaseOrderQuery(q, status, supplierId, page);
        return View(new PurchaseOrderListViewModel(await orders.ListAsync(query, cancellationToken), query, Has(Permissions.Purchasing.PurchaseOrdersCreate)));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersView)]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        await orders.GetAsync(id, cancellationToken) is { } order
            ? View(new PurchaseOrderDetailsViewModel(order, Has(Permissions.Purchasing.PurchaseOrdersCreate)))
            : NotFound();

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

    private void AddErrors(Result result)
    {
        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(string.Empty, error.Message);
        }
    }

    private bool Has(string permission) => User.HasClaim(AppClaimTypes.Permission, permission);
}
