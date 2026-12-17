using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.People.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.People.Controllers;

/// <summary>
/// A customer's account (FIN-02): collecting dues, the statement, and money receipts. The amounts settled per invoice
/// are worked out by <see cref="CustomerAccountService"/>; the form sends only the method, amount and reference.
/// </summary>
[Area("People")]
[Route("People/Customers/{customerId:int}")]
public sealed class CustomerAccountsController(CustomerAccountService accounts, PosQueryService pos) : Controller
{
    [HttpGet("dues")]
    [Authorize(Policy = Permissions.Sales.DuesCollect)]
    public async Task<IActionResult> Collect(int customerId, int? sale, CancellationToken cancellationToken) =>
        await CollectViewAsync(customerId, new CollectDueInput { SaleId = sale }, [], cancellationToken);

    [HttpPost("dues")]
    [Authorize(Policy = Permissions.Sales.DuesCollect)]
    public async Task<IActionResult> Collect(int customerId, [Bind(Prefix = "Collect")] CollectDueInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.PaymentMethodId is not { } methodId || input.Amount is not { } amount)
        {
            return await CollectViewAsync(customerId, input, ["Choose how the customer is paying and enter the amount."], cancellationToken);
        }

        var result = await accounts.CollectAsync(customerId,
            new DueCollectionRequest(methodId, amount, input.Reference, input.Notes, input.SaleId), cancellationToken);
        if (result.IsFailure)
        {
            return result.Errors[0].Code == DueCollectionErrors.NotFound
                ? NotFound()
                : await CollectViewAsync(customerId, input, result.Errors.Select(e => e.Message).ToList(), cancellationToken);
        }

        this.ToastSuccess($"Received {Formatting.Money.Format(amount)} ({result.Value.PaymentNumber}).");
        return RedirectToAction(nameof(CustomersController.Details), "Customers", new { id = customerId, received = result.Value.PaymentId });
    }

    [HttpGet("statement")]
    [Authorize(Policy = Permissions.Parties.CustomersView)]
    public async Task<IActionResult> Statement(int customerId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken) =>
        await accounts.StatementAsync(customerId, from, to, cancellationToken) is { } statement
            ? View(statement)
            : NotFound();

    /// <summary>The printable money receipt for one payment received from this customer.</summary>
    [HttpGet("receipts/{paymentId:int}")]
    [Authorize(Policy = Permissions.Parties.CustomersView)]
    public async Task<IActionResult> Receipt(int customerId, int paymentId, bool auto, CancellationToken cancellationToken) =>
        await accounts.ReceiptAsync(customerId, paymentId, cancellationToken) is { } receipt
            ? View(new DueReceiptViewModel(receipt, customerId, auto))
            : NotFound();

    private async Task<IActionResult> CollectViewAsync(int customerId, CollectDueInput input, IReadOnlyList<string> errors, CancellationToken cancellationToken)
    {
        if (await accounts.GetAccountAsync(customerId, cancellationToken) is not { } account)
        {
            return NotFound();
        }

        return View(nameof(Collect), new CollectDueViewModel(account, await pos.PaymentMethodsAsync(cancellationToken), input, errors));
    }
}
