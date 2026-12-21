using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Sales.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Sales.Controllers;

/// <summary>
/// The point-of-sale screen (POS-03) and its JSON endpoints. The script sends variants, quantities, requested
/// discounts, the customer and tenders; prices, totals and the sale itself come from <see cref="CheckoutService"/>.
/// Script POSTs carry the antiforgery token in the RequestVerificationToken header.
/// </summary>
[Area("Sales")]
[Route("Sales/Pos")]
public sealed class PosController(PosQueryService pos, CheckoutService checkout, HeldSaleService held, AppSettings settings) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Sales.Pos)]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        if (await pos.MySessionAsync(cancellationToken) is not { } session)
        {
            return View("NoRegister");
        }

        var policy = await settings.GetPricingPolicyAsync(cancellationToken);
        return View(new PosPageViewModel(session, await pos.CategoriesAsync(cancellationToken), await pos.PaymentMethodsAsync(cancellationToken),
            policy.MaxDiscountPercent, User.HasClaim(AppClaimTypes.Permission, Permissions.Sales.DiscountOverride),
            await pos.ItemGroupsAsync(cancellationToken), User.HasClaim(AppClaimTypes.Permission, Permissions.Parties.CustomersManage)));
    }

    [HttpGet("products")]
    [Authorize(Policy = Permissions.Sales.Pos)]
    public async Task<IActionResult> Products(string? q, int? categoryId, int? itemGroupId, bool inStock, CancellationToken cancellationToken) =>
        await pos.MySessionAsync(cancellationToken) is { } session
            ? Json(await pos.SearchAsync(session.WarehouseId, new PosSearch(q, categoryId, itemGroupId, inStock), cancellationToken))
            : Problem("Open a register before selling.", statusCode: StatusCodes.Status409Conflict);

    [HttpGet("scan")]
    [Authorize(Policy = Permissions.Sales.Pos)]
    public async Task<IActionResult> Scan(string? code, CancellationToken cancellationToken)
    {
        if (await pos.MySessionAsync(cancellationToken) is not { } session)
        {
            return Problem("Open a register before selling.", statusCode: StatusCodes.Status409Conflict);
        }

        return await pos.ScanAsync(session.WarehouseId, code, cancellationToken) is { } hit
            ? Json(new { product = hit.Product, variant = hit.Variant })
            : NotFound();
    }

    [HttpPost("preview")]
    [Authorize(Policy = Permissions.Sales.Pos)]
    public async Task<IActionResult> Preview([FromBody] PosCartDto cart, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cart);
        var result = await checkout.PreviewAsync(cart.CartLines(), cart.InvoiceDiscount?.ToDiscount(), cancellationToken);
        return result.IsSuccess ? Json(result.Value) : BadRequest(new { code = result.Errors[0].Code, message = result.Errors[0].Message });
    }

    /// <summary>Parks the cart (POS-08). No stock is reserved; resuming prices it again.</summary>
    [HttpPost("hold")]
    [Authorize(Policy = Permissions.Sales.Pos)]
    public async Task<IActionResult> Hold([FromBody] PosCartDto cart, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cart);
        var result = await held.HoldAsync(cart.ToHold(), cancellationToken);
        return result.IsSuccess ? Json(new { id = result.Value }) : BadRequest(new { code = result.Errors[0].Code, message = result.Errors[0].Message });
    }

    [HttpGet("held")]
    [Authorize(Policy = Permissions.Sales.Pos)]
    public async Task<IActionResult> Held(CancellationToken cancellationToken) => Json(await held.ListMineAsync(cancellationToken));

    [HttpPost("held/{id:int}/resume")]
    [Authorize(Policy = Permissions.Sales.Pos)]
    public async Task<IActionResult> Resume(int id, CancellationToken cancellationToken)
    {
        if (await pos.MySessionAsync(cancellationToken) is not { } session)
        {
            return Problem("Open a register before selling.", statusCode: StatusCodes.Status409Conflict);
        }

        return await held.ResumeAsync(id, session.WarehouseId, cancellationToken) is { } cart ? Json(cart) : NotFound();
    }

    [HttpPost("held/{id:int}/discard")]
    [Authorize(Policy = Permissions.Sales.Pos)]
    public async Task<IActionResult> Discard(int id, CancellationToken cancellationToken) =>
        await held.DiscardAsync(id, cancellationToken) ? NoContent() : NotFound();

    [HttpPost("checkout")]
    [Authorize(Policy = Permissions.Sales.Pos)]
    public async Task<IActionResult> Checkout([FromBody] PosCartDto cart, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cart);
        var result = await checkout.CheckoutAsync(cart.ToCheckout(), cancellationToken);
        return result.IsSuccess ? Json(result.Value) : BadRequest(new { code = result.Errors[0].Code, message = result.Errors[0].Message });
    }
}
