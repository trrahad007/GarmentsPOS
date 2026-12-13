using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Web.Areas.Inventory.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Inventory.Controllers;

/// <summary>Read-only stock views: by product, by size × colour and warehouse, movement history, low stock.</summary>
[Area("Inventory")]
[Route("Inventory/Stock")]
[Authorize(Policy = Permissions.Inventory.View)]
public sealed class StockController(StockQueryService stock, ProductService products) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? q, int? categoryId, int? warehouseId, bool low, int? page, CancellationToken cancellationToken)
    {
        var query = new StockProductQuery(q, categoryId, warehouseId, low, page);
        var rows = await stock.ListProductsAsync(query, cancellationToken);
        var options = await products.FormOptionsAsync(categoryId, null, cancellationToken);
        return View(new StockIndexViewModel(rows, query, options.Categories, await stock.WarehousesAsync(cancellationToken), Has(Permissions.Inventory.ValuationView)));
    }

    [HttpGet("{productId:int}")]
    public async Task<IActionResult> Product(int productId, int? warehouseId, CancellationToken cancellationToken)
    {
        if (await stock.GetProductAsync(productId, cancellationToken) is not { } product)
        {
            return NotFound();
        }

        var scope = warehouseId is { } id && product.Warehouses.Any(w => w.Id == id) ? warehouseId : null;
        return View(new ProductStockViewModel(product, scope, Has(Permissions.Inventory.ValuationView)));
    }

    [HttpGet("movements")]
    public async Task<IActionResult> Movements(string? q, int? warehouseId, StockTransactionType? type, DateOnly? from, DateOnly? to, int? variantId, int? page, CancellationToken cancellationToken)
    {
        var query = new MovementQuery(q, warehouseId, type, from, to, variantId, page);
        var rows = await stock.ListMovementsAsync(query, cancellationToken);
        return View(new MovementsViewModel(rows, query, await stock.WarehousesAsync(cancellationToken), Has(Permissions.Inventory.ValuationView)));
    }

    [HttpGet("low")]
    public async Task<IActionResult> Low(string? q, int? warehouseId, int? page, CancellationToken cancellationToken)
    {
        var query = new LowStockQuery(q, warehouseId, page);
        var rows = await stock.ListLowStockAsync(query, cancellationToken);
        return View(new LowStockViewModel(rows, query, await stock.WarehousesAsync(cancellationToken)));
    }

    private bool Has(string permission) => User.HasClaim(AppClaimTypes.Permission, permission);
}
