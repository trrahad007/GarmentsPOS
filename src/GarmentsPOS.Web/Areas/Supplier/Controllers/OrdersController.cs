using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.SupplierPortal;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Supplier.ViewModels;
using GarmentsPOS.Web.Extensions;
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
    public async Task<IActionResult> Index(string? q, SupplierOrderStage? stage, DateOnly? from, DateOnly? to, int? page, CancellationToken cancellationToken)
    {
        var query = new SupplierOrderQuery(q, stage, page, From: from, To: to);
        return View(new SupplierOrdersViewModel(await portal.ListAsync(query, cancellationToken), query));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        await portal.GetAsync(id, cancellationToken) is { } order ? View(order) : NotFound();

    /// <summary>The supplier's copy of the order as an A4 document (same filter as the details page: another supplier's → 404).</summary>
    [HttpGet("{id:int}/print")]
    public async Task<IActionResult> Print(int id, bool auto, CancellationToken cancellationToken) =>
        await portal.GetAsync(id, cancellationToken) is { } order ? View(new SupplierOrderPrintViewModel(order, auto)) : NotFound();

    [HttpPost("{id:int}/confirm")]
    [Authorize(Policy = Permissions.SupplierPortal.OrdersRespond)]
    public async Task<IActionResult> Confirm(int id, Guid version, CancellationToken cancellationToken) =>
        Answered(id, await portal.ConfirmAsync(id, version, cancellationToken), "Order confirmed. The shop has been told.");

    [HttpPost("{id:int}/decline")]
    [Authorize(Policy = Permissions.SupplierPortal.OrdersRespond)]
    public async Task<IActionResult> Decline(int id, Guid version, string? reason, CancellationToken cancellationToken) =>
        Answered(id, await portal.DeclineAsync(id, version, reason, cancellationToken), "Order declined. The shop has been told why.");

    private IActionResult Answered(int id, Result result, string success)
    {
        if (result.IsFailure)
        {
            if (result.Errors[0].Code == "supplierportal.not_found")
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
}
