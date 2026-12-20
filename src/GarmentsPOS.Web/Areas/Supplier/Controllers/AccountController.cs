using GarmentsPOS.Application.Features.SupplierPortal;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Supplier.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Supplier.Controllers;

/// <summary>The supplier's account with the shop (SUP-03): balance, receipts, payments and returns. Own data only.</summary>
[Area("Supplier")]
[Route("Supplier/Account")]
public sealed class AccountController(SupplierFinanceService finance) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.SupplierPortal.FinanceView)]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        await finance.GetAccountAsync(cancellationToken) is { } account ? View(account) : View("NoSupplier");

    [HttpGet("receipts/{id:int}")]
    [Authorize(Policy = Permissions.SupplierPortal.FinanceView)]
    public async Task<IActionResult> Receipt(int id, CancellationToken cancellationToken) =>
        await finance.GetReceiptAsync(id, cancellationToken) is { } receipt ? View(receipt) : NotFound();

    /// <summary>The supplier's copy of a goods received note as an A4 document. Own receipts only.</summary>
    [HttpGet("receipts/{id:int}/print")]
    [Authorize(Policy = Permissions.SupplierPortal.FinanceView)]
    public async Task<IActionResult> PrintReceipt(int id, bool auto, CancellationToken cancellationToken) =>
        await finance.GetReceiptAsync(id, cancellationToken) is { } receipt ? View(new SupplierReceiptPrintViewModel(receipt, auto)) : NotFound();
}
