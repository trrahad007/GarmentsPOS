using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Inventory.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Inventory.Controllers;

/// <summary>Stock transfers between warehouses (INV-06): posted on save, undone by moving them back.</summary>
[Area("Inventory")]
[Route("Inventory/Transfers")]
public sealed class TransfersController(StockTransferService transfers) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Inventory.Transfer)]
    public async Task<IActionResult> Index(int? warehouseId, int? page, CancellationToken cancellationToken)
    {
        var query = new StockTransferQuery(warehouseId, page);
        var form = await transfers.GetFormAsync(cancellationToken);
        return View(new StockTransferListViewModel(await transfers.ListAsync(query, cancellationToken), query, form?.Warehouses ?? []));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = Permissions.Inventory.Transfer)]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        await transfers.GetAsync(id, cancellationToken) is { } t ? View(new StockTransferDetailsViewModel(t)) : NotFound();

    [HttpGet("new")]
    [Authorize(Policy = Permissions.Inventory.Transfer)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        var form = await transfers.GetFormAsync(cancellationToken);
        return form is null ? Forbid() : View(new StockTransferFormViewModel { Form = form, FromWarehouseId = form.DefaultFromId, ToWarehouseId = form.DefaultToId });
    }

    [HttpPost("new")]
    [Authorize(Policy = Permissions.Inventory.Transfer)]
    public async Task<IActionResult> Create(StockTransferFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        var result = await transfers.CreateAsync(model.ToRequest(), cancellationToken);
        if (result.IsSuccess)
        {
            this.ToastSuccess("Stock moved.");
            return RedirectToAction(nameof(Details), new { id = result.Value });
        }

        model.Form = await transfers.GetFormAsync(cancellationToken);
        if (model.Form is null)
        {
            return Forbid();
        }

        model.Errors.AddRange(result.Errors.Select(e => e.Message));
        return View(model);
    }

    [HttpPost("{id:int}/reverse")]
    [Authorize(Policy = Permissions.Inventory.Transfer)]
    public async Task<IActionResult> Reverse(int id, CancellationToken cancellationToken)
    {
        var result = await transfers.ReverseAsync(id, cancellationToken);
        if (result.IsSuccess)
        {
            this.ToastSuccess("Moved back.");
            return RedirectToAction(nameof(Details), new { id = result.Value });
        }

        if (result.Errors[0].Code == StockTransferErrors.NotFound || await transfers.GetAsync(id, cancellationToken) is not { } details)
        {
            return NotFound();
        }

        var model = new StockTransferDetailsViewModel(details);
        model.Errors.AddRange(result.Errors.Select(e => e.Message));
        return View(nameof(Details), model);
    }
}
