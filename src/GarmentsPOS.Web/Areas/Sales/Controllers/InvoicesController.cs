using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.Web.Extensions;
using GarmentsPOS.Web.Areas.Sales.ViewModels;
using GarmentsPOS.Web.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Sales.Controllers;

/// <summary>
/// Invoice history, one invoice, and its printable copy (80 mm receipt or A4). Salespeople see their own sales,
/// managers and admins every sale; <see cref="SaleQueryService"/> decides, and an invoice someone may not see is a 404.
/// </summary>
[Area("Sales")]
[Route("Sales/Invoices")]
public sealed class InvoicesController(SaleQueryService sales, SaleCancellationService cancellations, SalesReturnService returns, AppSettings settings) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = AnyPermissionPolicies.SalesHistory)]
    public async Task<IActionResult> Index(string? q, SaleStatus? status, DateOnly? from, DateOnly? to, int? page, CancellationToken cancellationToken)
    {
        var query = new SaleQuery(q, status, from, to, page);
        return View(new InvoiceListViewModel(await sales.ListAsync(query, cancellationToken), query, sales.SeesAllSales));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = AnyPermissionPolicies.SalesHistory)]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        await DetailsViewAsync(id, [], cancellationToken);

    /// <summary>A manager cancels the sale: stock goes back and every payment is refunded (POS-06).</summary>
    [HttpPost("{id:int}/cancel")]
    [Authorize(Policy = Permissions.Sales.Cancel)]
    public async Task<IActionResult> Cancel(int id, [Bind(Prefix = "Cancel")] CancelSaleInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var result = await cancellations.CancelAsync(id, input.Version, input.Reason, cancellationToken);
        if (result.IsSuccess)
        {
            this.ToastSuccess("Sale cancelled. The items are back in stock and the payments refunded.");
            return RedirectToAction(nameof(Details), new { id });
        }

        return result.Errors[0].Code == SaleCancellationErrors.NotFound
            ? NotFound()
            : await DetailsViewAsync(id, result.Errors.Select(e => e.Message).ToList(), cancellationToken, input.Reason);
    }

    private async Task<IActionResult> DetailsViewAsync(int id, IReadOnlyList<string> errors, CancellationToken cancellationToken, string? reason = null)
    {
        if (await sales.GetAsync(id, cancellationToken) is not { } sale)
        {
            return NotFound();
        }

        var plan = sale.Status == SaleStatus.Completed ? await cancellations.PlanAsync(id, cancellationToken) : null;
        return View(nameof(Details), new InvoiceDetailsViewModel(sale, sales.SeesAllSales, plan, errors, reason,
            User.HasClaim(AppClaimTypes.Permission, Permissions.Sales.DuesCollect),
            User.HasClaim(AppClaimTypes.Permission, Permissions.Sales.ReturnsCreate),
            await returns.ForSaleAsync(id, cancellationToken)));
    }

    /// <summary>The printable invoice. <paramref name="auto"/> opens the print dialog on load (used right after a sale).</summary>
    [HttpGet("{id:int}/print")]
    [Authorize(Policy = AnyPermissionPolicies.SalesHistory)]
    public async Task<IActionResult> Print(int id, InvoicePaper paper, bool auto, CancellationToken cancellationToken)
    {
        if (await sales.GetAsync(id, cancellationToken) is not { } sale)
        {
            return NotFound();
        }

        return View(new InvoicePrintViewModel(sale, await settings.GetShopProfileAsync(cancellationToken),
            Enum.IsDefined(paper) ? paper : InvoicePaper.Receipt, auto));
    }
}
