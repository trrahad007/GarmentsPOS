using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.Sales.ViewModels;
using GarmentsPOS.Web.Extensions;
using GarmentsPOS.Web.Formatting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.Sales.Controllers;

/// <summary>
/// Exchanges (RET-03): choose what comes back from an invoice and what goes out, check the totals, then complete both
/// in one transaction. Prices, the credit and the difference all come from the server.
/// </summary>
[Area("Sales")]
[Route("Sales/Exchanges")]
public sealed class ExchangesController(ExchangeService exchanges, SalesReturnService returns, PosQueryService pos) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = Permissions.Sales.ReturnsCreate)]
    public async Task<IActionResult> Index(string? invoice, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(invoice))
        {
            if (await returns.FindSaleAsync(invoice, cancellationToken) is { } saleId)
            {
                return RedirectToAction(nameof(Create), new { sale = saleId });
            }

            ViewData["SearchError"] = $"No invoice numbered {invoice.Trim()}. Check the number on the receipt.";
        }

        ViewData["Search"] = invoice;
        return View();
    }

    [HttpGet("new")]
    [Authorize(Policy = Permissions.Sales.ReturnsCreate)]
    public async Task<IActionResult> Create(int sale, CancellationToken cancellationToken) =>
        await FormAsync(sale, new ExchangeInput { Key = Guid.NewGuid() }, null, [], cancellationToken);

    [HttpPost("new")]
    [Authorize(Policy = Permissions.Sales.ReturnsCreate)]
    public async Task<IActionResult> Create(int sale, [Bind(Prefix = "Exchange")] ExchangeInput input, string? step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Key == Guid.Empty)
        {
            input.Key = Guid.NewGuid();
        }

        var quote = await exchanges.QuoteAsync(sale, input.ReturnLines(), input.NewItems(), cancellationToken);
        if (quote.IsFailure)
        {
            return quote.Errors[0].Code == SalesReturnErrors.NotFound
                ? NotFound()
                : await FormAsync(sale, input, null, quote.Errors.Select(e => e.Message).ToList(), cancellationToken);
        }

        if (!string.Equals(step, "complete", StringComparison.Ordinal))
        {
            return await FormAsync(sale, input, quote.Value, [], cancellationToken);
        }

        var done = await exchanges.ExchangeAsync(input.ToRequest(sale), cancellationToken);
        if (done.IsFailure)
        {
            return await FormAsync(sale, input, quote.Value, done.Errors.Select(e => e.Message).ToList(), cancellationToken);
        }

        var d = done.Value;
        this.ToastSuccess($"Exchange done: {d.ReturnNumber} and {d.InvoiceNumber}.{(d.Change > 0 ? $" Give {Money.Format(d.Change)} change." : "")}");
        return RedirectToAction("Details", "Invoices", new { id = d.SaleId });
    }

    private async Task<IActionResult> FormAsync(int saleId, ExchangeInput input, ExchangeQuote? quote, IReadOnlyList<string> errors, CancellationToken cancellationToken)
    {
        if (await returns.GetReturnableAsync(saleId, cancellationToken) is not { } sale)
        {
            return NotFound();
        }

        return View(nameof(Create), new ExchangeFormViewModel(sale, await pos.PaymentMethodsAsync(cancellationToken), await returns.DamageReasonsAsync(cancellationToken),
            input, quote, errors, await pos.MySessionAsync(cancellationToken) is not null));
    }
}
