using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Inventory.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Inventory.Controllers;

/// <summary>Opening stock: counted quantities entered once, per product and warehouse, before sales start.</summary>
[Area("Inventory")]
[Route("Inventory/OpeningStock")]
[Authorize(Policy = Permissions.Inventory.OpeningBalance)]
public sealed class OpeningStockController(OpeningStockService openingStock, ProductService products) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? q, int? page, CancellationToken cancellationToken)
    {
        var rows = await products.ListAsync(new ProductQuery(q, Status: ProductStatusFilter.Active, Page: page), cancellationToken);
        return View(new OpeningStockIndexViewModel(rows, q, await openingStock.IsOpenAsync(cancellationToken)));
    }

    [HttpGet("{productId:int}")]
    public async Task<IActionResult> Edit(int productId, int? warehouseId, CancellationToken cancellationToken)
    {
        if (await openingStock.GetSheetAsync(productId, warehouseId, cancellationToken) is not { } sheet)
        {
            return NotFound();
        }

        return View(new OpeningStockFormViewModel { Sheet = sheet, WarehouseId = sheet.Warehouse.Id });
    }

    [HttpPost("{productId:int}")]
    public async Task<IActionResult> Edit(int productId, OpeningStockFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (await openingStock.GetSheetAsync(productId, model.WarehouseId, cancellationToken) is not { } sheet || sheet.Warehouse.Id != model.WarehouseId)
        {
            return NotFound();
        }

        model.Sheet = sheet;
        // Only this product's variants can be posted from this page.
        var allowed = sheet.Rows.Select(r => r.VariantId).ToHashSet();
        if (model.Lines.Any(l => !allowed.Contains(l.VariantId)))
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await openingStock.PostAsync(model.ToInput(), cancellationToken);
        if (result.IsFailure)
        {
            ModelState.AddModelError(string.Empty, result.Errors[0].Message);
            return View(model);
        }

        var posted = result.Value;
        this.ToastSuccess($"Posted opening stock for {posted.Variants} item{(posted.Variants == 1 ? "" : "s")} ({posted.Units:N0} units) into {sheet.Warehouse.Name}.");
        return RedirectToAction(nameof(Edit), new { productId, warehouseId = model.WarehouseId });
    }
}
