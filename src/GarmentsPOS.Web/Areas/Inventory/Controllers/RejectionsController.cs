using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Inventory.ViewModels;
using GarmentsPOS.Web.Authorization;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Inventory.Controllers;

/// <summary>The rejections register (INV-04): goods held apart, and what was done with them.</summary>
[Area("Inventory")]
[Route("Inventory/Rejections")]
public sealed class RejectionsController(RejectionService rejections) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = AnyPermissionPolicies.Rejections)]
    public async Task<IActionResult> Index(RejectionFilter status, GarmentsPOS.Domain.Inventory.RejectionSource? source, string? q, int? page, CancellationToken cancellationToken)
    {
        var query = new RejectionQuery(status, source, q, page);
        return View(new RejectionListViewModel(await rejections.ListAsync(query, cancellationToken), query));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = AnyPermissionPolicies.Rejections)]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken) =>
        await rejections.GetAsync(id, cancellationToken) is { } details ? View(new RejectionDetailsViewModel(details, [], null)) : NotFound();

    [HttpPost("{id:int}/scrap")]
    [Authorize(Policy = Permissions.Inventory.RejectionsManage)]
    public async Task<IActionResult> Scrap(int id, [Bind(Prefix = "Resolve")] ResolveRejectionInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var result = await rejections.ScrapAsync(id, input.Version, input.Quantity, input.Notes, cancellationToken);
        return await DoneAsync(id, result, $"{input.Quantity} written off.", input, cancellationToken);
    }

    [HttpPost("{id:int}/restock")]
    [Authorize(Policy = Permissions.Inventory.RejectionsRestock)]
    public async Task<IActionResult> Restock(int id, [Bind(Prefix = "Resolve")] ResolveRejectionInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var result = await rejections.RestockAsync(id, input.Version, input.Quantity, input.Notes, cancellationToken);
        return await DoneAsync(id, result, $"{input.Quantity} put back into stock.", input, cancellationToken);
    }

    private async Task<IActionResult> DoneAsync(int id, Result result, string success, ResolveRejectionInput input, CancellationToken cancellationToken)
    {
        if (result.IsSuccess)
        {
            this.ToastSuccess(success);
            return RedirectToAction(nameof(Details), new { id });
        }

        if (result.Errors[0].Code == RejectionErrors.NotFound || await rejections.GetAsync(id, cancellationToken) is not { } details)
        {
            return NotFound();
        }

        return View(nameof(Details), new RejectionDetailsViewModel(details, result.Errors.Select(e => e.Message).ToList(), input));
    }
}
