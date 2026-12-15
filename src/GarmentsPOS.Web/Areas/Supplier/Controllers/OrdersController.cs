using GarmentsPOS.Application.Features.SupplierPortal;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Supplier.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Supplier.Controllers;

/// <summary>
/// The supplier's own purchase orders. The supplier comes from the sign-in claim inside
/// <see cref="SupplierPortalService"/>; another supplier's order, or one not yet approved, is a 404.
/// </summary>
[Area("Supplier")]
[Route("Supplier/Orders")]
[Authorize(Policy = Permissions.SupplierPortal.OrdersView)]
public sealed class OrdersController(SupplierPortalService portal) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? q, SupplierOrderStage? stage, int? page, CancellationToken cancellationToken)
    {
        var query = new SupplierOrderQuery(q, stage, page);
        return View(new SupplierOrdersViewModel(await portal.ListAsync(query, cancellationToken), query));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        await portal.GetAsync(id, cancellationToken) is { } order ? View(order) : NotFound();
}
