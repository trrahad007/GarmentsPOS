using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Sales;

/// <summary>One payment that goes back to the customer when a sale is cancelled.</summary>
public sealed record SaleRefund(int PaymentId, string PaymentNumber, int PaymentMethodId, string Method, bool IsCash, decimal Amount);

/// <summary>
/// What cancelling a sale would do, or why it can't be cancelled (shown before the manager confirms).
/// <see cref="CashFrom"/> names the register the cash comes out of.
/// </summary>
public sealed record SaleCancellationPlan(string? Blocker, IReadOnlyList<SaleRefund> Refunds, int? CashSessionId, string? CashFrom = null)
{
    public bool CanCancel => Blocker is null;

    public decimal CashRefund => Refunds.Where(r => r.IsCash).Sum(r => r.Amount);
}

public static class SaleCancellationErrors
{
    public const string Forbidden = "sale.cancel_forbidden";
    public const string NotFound = "sale.not_found";
    public const string NoRegister = "sale.cancel_register";
    public const string NotEnoughCash = "sale.cancel_cash";
}

/// <summary>
/// Cancelling a sale (POS-06; docs/BUSINESS_WORKFLOWS.md §2): a manager reverses a completed sale with no returns,
/// by default only on the day it was made. In one transaction the stock goes back (<c>SaleCancellation</c> movements
/// at each line's cost), every payment received is refunded by the same method (cash from the register that took the
/// sale while it is still open, else from the manager's own open register, never more than that drawer holds),
/// and the sale becomes <c>Cancelled</c> with the reason. Nothing is deleted; later corrections are returns (RET-01).
/// </summary>
public sealed class SaleCancellationService(
    IApplicationDbContext db,
    StockService stock,
    PaymentService payments,
    CashRegisterService registers,
    AppSettings settings,
    ICurrentUser currentUser,
    IClock clock,
    IBusinessCalendar calendar)
{
    /// <summary>When true (the default), only sales made today (Dhaka business date) can be cancelled.</summary>
    public const string SameDayOnly = "Sales.CancelSameDayOnly";

    public const int ReasonLength = 500;

    /// <summary>The refunds a cancellation would make and anything that stops it; null when the user may not cancel or can't see the sale.</summary>
    public async Task<SaleCancellationPlan?> PlanAsync(int saleId, CancellationToken cancellationToken = default)
    {
        if (!currentUser.HasPermission(Permissions.Sales.Cancel))
        {
            return null;
        }

        var sale = await db.Sales.AsNoTracking().Where(s => s.Id == saleId)
            .Select(s => new { s.InvoiceNumber, s.Status, s.BusinessDate, s.CashRegisterSessionId, Returned = s.Lines.Any(l => l.QuantityReturned > 0) || db.SalesReturns.Any(r => r.SaleId == s.Id && r.Status != SalesReturnStatus.Rejected) })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (sale is null)
        {
            return null;
        }

        var refunds = await RefundsAsync(saleId, cancellationToken).ConfigureAwait(false);
        var drawer = await CashDrawerAsync(sale.CashRegisterSessionId, refunds, cancellationToken).ConfigureAwait(false);
        var blocker = await BlockerAsync(sale.InvoiceNumber, sale.Status, sale.BusinessDate, sale.Returned, cancellationToken).ConfigureAwait(false)
            ?? drawer.Error?.Message;
        return new SaleCancellationPlan(blocker, refunds, drawer.SessionId, drawer.Name);
    }

    public async Task<Result> CancelAsync(int saleId, Guid version, string? reason, CancellationToken cancellationToken = default)
    {
        if (!currentUser.HasPermission(Permissions.Sales.Cancel))
        {
            return Result.Fail(SaleCancellationErrors.Forbidden, "Only a manager can cancel a sale.");
        }

        var cleanReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (cleanReason is null || cleanReason.Length > ReasonLength)
        {
            return Result.Fail("sale.cancel_reason", cleanReason is null
                ? "Say why the sale is being cancelled, for example \"Customer changed their mind at the counter\"."
                : $"Use {ReasonLength} characters or fewer for the reason.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var sale = await db.Sales.Include(s => s.Lines).SingleOrDefaultAsync(s => s.Id == saleId, cancellationToken).ConfigureAwait(false);
        if (sale is null)
        {
            return Result.Fail(SaleCancellationErrors.NotFound, "That sale doesn't exist.");
        }

        if (sale.Version != version)
        {
            return Result.Fail("sale.changed", $"{sale.InvoiceNumber} changed while you were looking at it (a payment or another cancellation). Check it and try again.");
        }

        if (await BlockerAsync(sale.InvoiceNumber, sale.Status, sale.BusinessDate, sale.Lines.Any(l => l.QuantityReturned > 0)
            || await db.SalesReturns.AnyAsync(r => r.SaleId == saleId && r.Status != SalesReturnStatus.Rejected, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false) is { } blocker)
        {
            return Result.Fail("sale.cancel_not_allowed", blocker);
        }

        var refunds = await RefundsAsync(saleId, cancellationToken).ConfigureAwait(false);
        var drawer = await CashDrawerAsync(sale.CashRegisterSessionId, refunds, cancellationToken).ConfigureAwait(false);
        if (drawer.Error is { } drawerError)
        {
            return Result.Fail(drawerError);
        }

        // 1. The sale: cancelled, nothing owed. Saving now also claims its version, so a racing cancellation or payment fails.
        sale.Status = SaleStatus.Cancelled;
        sale.CancelledAt = clock.UtcNow;
        sale.CancelledById = currentUser.UserId;
        sale.CancellationReason = cleanReason;
        sale.DueAmount = 0m;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // 2. The stock goes back to the warehouse it was sold from, at the cost recorded on each line.
        var lines = sale.Lines.OrderBy(l => l.VariantId).ThenBy(l => l.Id).ToList();
        var variantIds = lines.Select(l => l.VariantId).Distinct().ToList();
        var onHand = await db.StockBalances.Where(b => variantIds.Contains(b.VariantId))
            .GroupBy(b => b.VariantId).Select(g => new { VariantId = g.Key, Total = g.Sum(b => b.QuantityOnHand) })
            .ToDictionaryAsync(x => x.VariantId, x => x.Total, cancellationToken).ConfigureAwait(false);
        var variants = await db.ProductVariants.IgnoreQueryFilters().Where(v => variantIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, cancellationToken).ConfigureAwait(false);
        foreach (var line in lines)
        {
            var variant = variants[line.VariantId];
            variant.AverageCost = AverageCost.Blend(onHand.GetValueOrDefault(line.VariantId), variant.AverageCost, line.Quantity, line.UnitCost);
            onHand[line.VariantId] = onHand.GetValueOrDefault(line.VariantId) + line.Quantity;
            var moved = await stock.IncreaseAsync(new StockMovement(line.VariantId, sale.WarehouseId, line.Quantity,
                StockTransactionType.SaleCancellation, StockSourceType.Sale, sale.Id, line.Id, line.UnitCost, $"Cancelled {sale.InvoiceNumber}"),
                cancellationToken).ConfigureAwait(false);
            if (moved.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return Result.Fail(moved.Errors[0]);
            }
        }

        // 3. Every payment received goes back the way it came; cash from the manager's own open register.
        foreach (var refund in refunds)
        {
            var posted = await payments.PostAsync(new PaymentRequest(
                PaymentDirection.Outbound, refund.PaymentMethodId, refund.Amount,
                [new AllocationRequest(AllocationTarget.Sale, sale.Id, refund.Amount)],
                TransactionReference: $"Refund of {refund.PaymentNumber}",
                CustomerId: sale.CustomerId,
                CashRegisterSessionId: refund.IsCash ? drawer.SessionId : null,
                Notes: $"{sale.InvoiceNumber} cancelled: {cleanReason}",
                RefundThroughSaleRegister: refund.IsCash && drawer.SessionId == sale.CashRegisterSessionId), cancellationToken).ConfigureAwait(false);
            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return Result.Fail(posted.Errors[0]);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    private async Task<string?> BlockerAsync(string invoice, SaleStatus status, DateOnly businessDate, bool hasReturns, CancellationToken cancellationToken)
    {
        if (status == SaleStatus.Cancelled)
        {
            return $"{invoice} is already cancelled.";
        }

        if (hasReturns)
        {
            return $"Items from {invoice} have been returned (or a return is waiting), so it can't be cancelled. Use a return for the rest.";
        }

        if (businessDate != calendar.Today && await settings.GetBoolAsync(SameDayOnly, true, cancellationToken).ConfigureAwait(false))
        {
            return $"{invoice} was made on {businessDate:d MMM yyyy}. Only today's sales can be cancelled; use a return instead.";
        }

        return null;
    }

    /// <summary>The posted payments received for the sale, each to be paid back in full by its own method.</summary>
    private async Task<IReadOnlyList<SaleRefund>> RefundsAsync(int saleId, CancellationToken cancellationToken) =>
        await db.PaymentAllocations.AsNoTracking()
            .Where(a => a.SaleId == saleId && a.Payment!.Status == PaymentStatus.Posted && a.Payment.Direction == PaymentDirection.Inbound)
            .OrderBy(a => a.PaymentId)
            .Select(a => new SaleRefund(a.PaymentId, a.Payment!.PaymentNumber, a.Payment.PaymentMethodId, a.Payment.PaymentMethod!.Name,
                a.Payment.PaymentMethod.IsCash, a.Amount))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    private sealed record CashDrawer(int? SessionId, string? Name, Error? Error);

    /// <summary>
    /// Where cash refunds come from: the register that took the sale if it is still open (the money is in that drawer),
    /// otherwise the manager's own open register. Either way the drawer must hold at least the cash being paid back.
    /// </summary>
    private async Task<CashDrawer> CashDrawerAsync(int saleSessionId, IReadOnlyList<SaleRefund> refunds, CancellationToken cancellationToken)
    {
        var cash = refunds.Where(r => r.IsCash).Sum(r => r.Amount);
        if (cash == 0m)
        {
            return new CashDrawer(null, null, null);
        }

        var open = db.CashRegisterSessions.AsNoTracking().Where(s => s.Status == CashRegisterSessionStatus.Open);
        var session = await open.Where(s => s.Id == saleSessionId).Select(s => new { s.Id, s.CashRegister!.Name })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            ?? (currentUser.EmployeeId is { } employeeId
                ? await open.Where(s => s.OpenedByEmployeeId == employeeId).Select(s => new { s.Id, s.CashRegister!.Name })
                    .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
                : null);
        if (session is null)
        {
            return new CashDrawer(null, null, new Error(SaleCancellationErrors.NoRegister,
                $"৳{cash:N2} cash goes back to the customer, but the register that took this sale is closed. Open your own cash register to pay it out."));
        }

        var inDrawer = await registers.ExpectedCashInOpenSessionAsync(session.Id, cancellationToken).ConfigureAwait(false) ?? 0m;
        return inDrawer < cash
            ? new CashDrawer(session.Id, session.Name, new Error(SaleCancellationErrors.NotEnoughCash,
                $"{session.Name} should hold only ৳{inDrawer:N2}, less than the ৳{cash:N2} cash to pay back. Pay it from a register with enough cash, or use a return later."))
            : new CashDrawer(session.Id, session.Name, null);
    }
}
