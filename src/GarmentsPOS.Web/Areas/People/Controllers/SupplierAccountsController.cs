using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Areas.People.ViewModels;
using GarmentsPOS.Web.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Areas.People.Controllers;

/// <summary>
/// What the shop owes a supplier (FIN-03): paying, the statement and payment vouchers. Amounts per receipt are worked out
/// by <see cref="SupplierAccountService"/>; the form sends only the method, amount, reference and notes.
/// </summary>
[Area("People")]
[Route("People/Suppliers/{supplierId:int}")]
public sealed class SupplierAccountsController(SupplierAccountService accounts, PosQueryService pos, CashRegisterService registers) : Controller
{
    [HttpGet("pay")]
    [Authorize(Policy = Permissions.Finance.SupplierPaymentsCreate)]
    public async Task<IActionResult> Pay(int supplierId, int? receipt, CancellationToken cancellationToken) =>
        await PayViewAsync(supplierId, new PaySupplierInput { GoodsReceiptId = receipt }, [], cancellationToken);

    [HttpPost("pay")]
    [Authorize(Policy = Permissions.Finance.SupplierPaymentsCreate)]
    public async Task<IActionResult> Pay(int supplierId, [Bind(Prefix = "Pay")] PaySupplierInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.PaymentMethodId is not { } methodId || input.Amount is not { } amount)
        {
            return await PayViewAsync(supplierId, input, ["Choose how you are paying and enter the amount."], cancellationToken);
        }

        var result = await accounts.PayAsync(supplierId,
            new SupplierPaymentRequest(methodId, amount, input.Reference, input.Notes, input.GoodsReceiptId), cancellationToken);
        if (result.IsFailure)
        {
            return result.Errors[0].Code == SupplierPaymentErrors.NotFound
                ? NotFound()
                : await PayViewAsync(supplierId, input, result.Errors.Select(e => e.Message).ToList(), cancellationToken);
        }

        this.ToastSuccess($"Paid {Formatting.Money.Format(amount)} ({result.Value.PaymentNumber}){(result.Value.ThroughRegister ? " from your register" : "")}.");
        return RedirectToAction(nameof(SuppliersController.Details), "Suppliers", new { id = supplierId, paid = result.Value.PaymentId });
    }

    [HttpGet("statement")]
    [Authorize(Policy = Permissions.Finance.BalancesView)]
    public async Task<IActionResult> Statement(int supplierId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken) =>
        await accounts.StatementAsync(supplierId, from, to, cancellationToken) is { } statement ? View(statement) : NotFound();

    [HttpGet("vouchers/{paymentId:int}")]
    [Authorize(Policy = Permissions.Finance.BalancesView)]
    public async Task<IActionResult> Voucher(int supplierId, int paymentId, bool auto, CancellationToken cancellationToken) =>
        await accounts.VoucherAsync(supplierId, paymentId, cancellationToken) is { } voucher
            ? View(new SupplierVoucherViewModel(voucher, supplierId, auto))
            : NotFound();

    private async Task<IActionResult> PayViewAsync(int supplierId, PaySupplierInput input, IReadOnlyList<string> errors, CancellationToken cancellationToken)
    {
        if (await accounts.GetAccountAsync(supplierId, cancellationToken) is not { } account)
        {
            return NotFound();
        }

        return View(nameof(Pay), new PaySupplierViewModel(account, await pos.PaymentMethodsAsync(cancellationToken), input, errors,
            await registers.MyOpenSessionAsync(cancellationToken) is not null));
    }
}
