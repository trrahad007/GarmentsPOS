using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Domain.Sales;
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
public sealed class InvoicesController(SaleQueryService sales, AppSettings settings) : Controller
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
        await sales.GetAsync(id, cancellationToken) is { } sale
            ? View(new InvoiceDetailsViewModel(sale, sales.SeesAllSales))
            : NotFound();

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
