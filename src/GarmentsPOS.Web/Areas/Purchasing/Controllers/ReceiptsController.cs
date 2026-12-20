using GarmentsPOS.Application.Features.Purchasing;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Purchasing.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Purchasing.Controllers;

/// <summary>Goods receipts: receiving deliveries against purchase orders (PUR-04) and the receipts they create.</summary>
[Area("Purchasing")]
[Route("Purchasing/Receipts")]
public sealed class ReceiptsController(GoodsReceiptService receipts) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersView)]
    public async Task<IActionResult> Index(string? q, int? supplierId, DateOnly? from, DateOnly? to, int? page, CancellationToken cancellationToken)
    {
        var query = new GoodsReceiptQuery(q, supplierId, page, From: from, To: to);
        return View(new GoodsReceiptListViewModel(await receipts.ListAsync(query, cancellationToken), query));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersView)]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        await receipts.GetAsync(id, cancellationToken) is { } receipt ? View(receipt) : NotFound();

    /// <summary>The goods received note as an A4 document for filing or for the supplier's delivery person.</summary>
    [HttpGet("{id:int}/print")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersView)]
    public async Task<IActionResult> Print(int id, bool auto, CancellationToken cancellationToken) =>
        await receipts.GetAsync(id, cancellationToken) is { } receipt ? View(new GoodsReceiptPrintViewModel(receipt, auto)) : NotFound();

    [HttpGet("new/{orderId:int}")]
    [Authorize(Policy = Permissions.Purchasing.Receive)]
    public async Task<IActionResult> Create(int orderId, CancellationToken cancellationToken)
    {
        var form = await receipts.GetFormAsync(orderId, cancellationToken);
        if (form is null)
        {
            return NotFound();
        }

        if (!form.CanReceive)
        {
            this.ToastInfo($"There's nothing left to receive on {form.PoNumber}.");
            return RedirectToAction("Details", "Orders", new { id = orderId });
        }

        return View(new ReceiveGoodsViewModel { Form = form, Version = form.Version });
    }

    [HttpPost("new/{orderId:int}")]
    [Authorize(Policy = Permissions.Purchasing.Receive)]
    public async Task<IActionResult> Create(int orderId, ReceiveGoodsViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        var changed = false;
        if (ModelState.IsValid)
        {
            var result = await receipts.PostAsync(orderId, model.ToInput(), cancellationToken);
            if (result.IsSuccess)
            {
                this.ToastSuccess("Receipt posted. Accepted goods are now in stock.");
                return RedirectToAction(nameof(Details), new { id = result.Value });
            }

            if (result.Errors[0].Code == "grn.not_found")
            {
                return NotFound();
            }

            changed = result.Errors[0].Code == "grn.changed";

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Message);
            }
        }

        model.Form = await receipts.GetFormAsync(orderId, cancellationToken);
        if (model.Form is null)
        {
            return NotFound();
        }

        if (changed)
        {
            // Show the order as it is now; the entered quantities stay so they can be checked against what's left.
            model.Version = model.Form.Version;
        }

        return View(model);
    }
}
