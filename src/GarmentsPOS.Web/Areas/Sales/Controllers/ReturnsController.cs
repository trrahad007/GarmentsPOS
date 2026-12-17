using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.Web.Areas.Sales.ViewModels;
using GarmentsPOS.Web.Authorization;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Sales.Controllers;

/// <summary>
/// Sales returns (RET-01): find the invoice, choose items and condition, and the server prices the refund. Approval of
/// returns outside the window or limit is a manager's (never the person who took it); the service checks all of it.
/// </summary>
[Area("Sales")]
[Route("Sales/Returns")]
public sealed class ReturnsController(SalesReturnService returns, PosQueryService pos, AppSettings settings) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = AnyPermissionPolicies.SalesReturns)]
    public async Task<IActionResult> Index(SalesReturnStatus? status, string? invoice, int? page, CancellationToken cancellationToken)
    {
        string? searchError = null;
        if (!string.IsNullOrWhiteSpace(invoice))
        {
            if (await returns.FindSaleAsync(invoice, cancellationToken) is { } saleId)
            {
                return RedirectToAction(nameof(Create), new { sale = saleId });
            }

            searchError = $"No invoice numbered {invoice.Trim()}. Check the number on the receipt.";
        }

        var query = new SalesReturnQuery(status, page);
        return View(new ReturnListViewModel(await returns.ListAsync(query, cancellationToken), query,
            User.HasClaim(AppClaimTypes.Permission, Permissions.Sales.ReturnsCreate), invoice, searchError));
    }

    [HttpGet("new")]
    [Authorize(Policy = Permissions.Sales.ReturnsCreate)]
    public async Task<IActionResult> Create(int sale, CancellationToken cancellationToken) =>
        await FormAsync(sale, new ReturnInput(), [], cancellationToken);

    [HttpPost("new")]
    [Authorize(Policy = Permissions.Sales.ReturnsCreate)]
    public async Task<IActionResult> Create(int sale, [Bind(Prefix = "Return")] ReturnInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var result = await returns.CreateAsync(input.ToRequest(sale), cancellationToken);
        if (result.IsFailure)
        {
            return result.Errors[0].Code == SalesReturnErrors.NotFound
                ? NotFound()
                : await FormAsync(sale, input, result.Errors.Select(e => e.Message).ToList(), cancellationToken);
        }

        var created = result.Value;
        this.ToastSuccess(created.Status == SalesReturnStatus.Completed
            ? $"{created.ReturnNumber} done.{(created.MoneyRefund > 0 ? $" Give back {Formatting.Money.Format(created.MoneyRefund)}." : "")}"
            : $"{created.ReturnNumber} is waiting for a manager's approval. Nothing has been refunded yet.");
        return RedirectToAction(nameof(Details), new { id = created.Id });
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = AnyPermissionPolicies.SalesReturns)]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        await returns.GetAsync(id, cancellationToken) is { } details ? View(new ReturnDetailsViewModel(details, [])) : NotFound();

    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = Permissions.Sales.ReturnsApprove)]
    public async Task<IActionResult> Approve(int id, Guid version, CancellationToken cancellationToken)
    {
        var result = await returns.ApproveAsync(id, version, cancellationToken);
        return await DecidedAsync(id, result, "Return approved. The goods and the refund have been recorded.", null, cancellationToken);
    }

    [HttpPost("{id:int}/reject")]
    [Authorize(Policy = Permissions.Sales.ReturnsApprove)]
    public async Task<IActionResult> Reject(int id, Guid version, string? reason, CancellationToken cancellationToken)
    {
        var result = await returns.RejectAsync(id, version, reason, cancellationToken);
        return await DecidedAsync(id, result, "Return rejected. Nothing was refunded.", reason, cancellationToken);
    }

    /// <summary>The printable return slip (80 mm).</summary>
    [HttpGet("{id:int}/print")]
    [Authorize(Policy = AnyPermissionPolicies.SalesReturns)]
    public async Task<IActionResult> Print(int id, bool auto, CancellationToken cancellationToken) =>
        await returns.GetAsync(id, cancellationToken) is { } details
            ? View(new ReturnSlipViewModel(details, await settings.GetShopProfileAsync(cancellationToken), auto))
            : NotFound();

    private async Task<IActionResult> DecidedAsync(int id, Application.Common.Results.Result result, string success, string? reason, CancellationToken cancellationToken)
    {
        if (result.IsSuccess)
        {
            this.ToastSuccess(success);
            return RedirectToAction(nameof(Details), new { id });
        }

        if (result.Errors[0].Code == SalesReturnErrors.NotFound || await returns.GetAsync(id, cancellationToken) is not { } details)
        {
            return NotFound();
        }

        return View(nameof(Details), new ReturnDetailsViewModel(details, result.Errors.Select(e => e.Message).ToList(), reason));
    }

    private async Task<IActionResult> FormAsync(int saleId, ReturnInput input, IReadOnlyList<string> errors, CancellationToken cancellationToken)
    {
        if (await returns.GetReturnableAsync(saleId, cancellationToken) is not { } sale)
        {
            return NotFound();
        }

        return View(nameof(Create), new ReturnFormViewModel(sale, await pos.PaymentMethodsAsync(cancellationToken),
            await returns.DamageReasonsAsync(cancellationToken), input, errors));
    }
}
