using GarmentsPOS.Application.Features.Purchasing;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.Web.Areas.Purchasing.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Purchasing.Controllers;

/// <summary>Purchase returns (RET-02): goods sent back to suppliers from a goods receipt.</summary>
[Area("Purchasing")]
[Route("Purchasing/Returns")]
public sealed class ReturnsController(PurchaseReturnService returns) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersView)]
    public async Task<IActionResult> Index(PurchaseReturnStatus? status, int? page, CancellationToken cancellationToken)
    {
        var query = new PurchaseReturnQuery(status, page);
        return View(new PurchaseReturnListViewModel(await returns.ListAsync(query, cancellationToken), query));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = Permissions.Purchasing.PurchaseOrdersView)]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        await returns.GetAsync(id, cancellationToken) is { } r ? View(new PurchaseReturnDetailsViewModel(r)) : NotFound();

    [HttpGet("new/{receiptId:int}")]
    [Authorize(Policy = Permissions.Purchasing.ReturnsCreate)]
    public async Task<IActionResult> Create(int receiptId, CancellationToken cancellationToken)
    {
        var receipt = await returns.GetReturnableAsync(receiptId, cancellationToken);
        return receipt is null ? NotFound() : View(new PurchaseReturnFormViewModel { Receipt = receipt });
    }

    [HttpPost("new/{receiptId:int}")]
    [Authorize(Policy = Permissions.Purchasing.ReturnsCreate)]
    public async Task<IActionResult> Create(int receiptId, PurchaseReturnFormViewModel model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        var result = await returns.CreateAsync(model.ToRequest(receiptId), cancellationToken);
        if (result.IsSuccess)
        {
            this.ToastSuccess("Return requested. A manager has to approve it before the goods leave.");
            return RedirectToAction(nameof(Details), new { id = result.Value });
        }

        if (result.Errors[0].Code == PurchaseReturnErrors.NotFound)
        {
            return NotFound();
        }

        model.Receipt = await returns.GetReturnableAsync(receiptId, cancellationToken);
        if (model.Receipt is null)
        {
            return NotFound();
        }

        model.Errors.AddRange(result.Errors.Select(e => e.Message));
        return View(model);
    }

    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = Permissions.Purchasing.ReturnsApprove)]
    public async Task<IActionResult> Approve(int id, Guid version, CancellationToken cancellationToken)
    {
        var result = await returns.ApproveAsync(id, version, cancellationToken);
        return await AfterAsync(id, result, "Return approved. The goods are out of stock and the supplier's balance is credited.", null, cancellationToken);
    }

    [HttpPost("{id:int}/reject")]
    [Authorize(Policy = Permissions.Purchasing.ReturnsApprove)]
    public async Task<IActionResult> Reject(int id, Guid version, string? reason, CancellationToken cancellationToken)
    {
        var result = await returns.RejectAsync(id, version, reason, cancellationToken);
        return await AfterAsync(id, result, "Return rejected.", m => m.RejectReason = reason, cancellationToken);
    }

    [HttpPost("{id:int}/dispatch")]
    [Authorize(Policy = Permissions.Purchasing.ReturnsCreate)]
    public async Task<IActionResult> Dispatch(int id, Guid version, string? reference, CancellationToken cancellationToken)
    {
        var result = await returns.DispatchAsync(id, version, reference, cancellationToken);
        return await AfterAsync(id, result, "Marked as sent back to the supplier.", m => m.DispatchReference = reference, cancellationToken);
    }

    private async Task<IActionResult> AfterAsync(int id, Application.Common.Results.Result result, string success,
        Action<PurchaseReturnDetailsViewModel>? keep, CancellationToken cancellationToken)
    {
        if (result.IsSuccess)
        {
            this.ToastSuccess(success);
            return RedirectToAction(nameof(Details), new { id });
        }

        if (result.Errors[0].Code == PurchaseReturnErrors.NotFound)
        {
            return NotFound();
        }

        if (result.Errors[0].Code == PurchaseReturnErrors.Forbidden)
        {
            return Forbid();
        }

        var details = await returns.GetAsync(id, cancellationToken);
        if (details is null)
        {
            return NotFound();
        }

        var model = new PurchaseReturnDetailsViewModel(details);
        model.Errors.AddRange(result.Errors.Select(e => e.Message));
        keep?.Invoke(model);
        return View(nameof(Details), model);
    }
}
