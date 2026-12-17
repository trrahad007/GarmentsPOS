using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Finance;

/// <summary>
/// Supplier payables (FIN-03; docs/BUSINESS_WORKFLOWS.md §1 step 8, docs/DATABASE_DESIGN.md §3.6). What the shop owes a
/// supplier is Σ accepted value of their goods receipts − payments made (purchase returns join with RET-02). A payment
/// is one outbound payment through <see cref="PaymentService"/>, split across the supplier's unpaid receipts oldest first
/// (or one chosen receipt). Balances need <c>finance.balances.view</c>; paying needs <c>finance.supplierpayments.create</c>.
/// Cash goes out through the payer's open register when they have one (never more than it holds), otherwise it is
/// recorded as paid from outside the tills.
/// </summary>
public sealed class SupplierAccountService(
    IApplicationDbContext db,
    PaymentService payments,
    CashRegisterService registers,
    ICurrentUser currentUser,
    IBusinessCalendar calendar,
    IUserNames userNames)
{
    public const int RecentPaymentCount = 10;

    /// <summary>The supplier's account, or null without <c>finance.balances.view</c> or when the supplier doesn't exist.</summary>
    public async Task<SupplierAccount?> GetAccountAsync(int supplierId, CancellationToken cancellationToken = default)
    {
        if (!currentUser.HasPermission(Permissions.Finance.BalancesView))
        {
            return null;
        }

        var supplier = await db.Suppliers.IgnoreQueryFilters().AsNoTracking().Where(s => s.Id == supplierId)
            .Select(s => new { s.Id, s.SupplierCode, s.SupplierName }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (supplier is null)
        {
            return null;
        }

        var recent = await db.Payments.AsNoTracking()
            .Where(p => p.SupplierId == supplierId && p.Direction == PaymentDirection.Outbound)
            .OrderByDescending(p => p.PaidAt).ThenByDescending(p => p.Id).Take(RecentPaymentCount)
            .Select(p => new { p.Id, p.PaymentNumber, p.PaidAt, Method = p.PaymentMethod!.Name, p.Amount, p.Status })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var receipts = await OpenReceiptsAsync(supplierId, cancellationToken).ConfigureAwait(false);
        return new SupplierAccount(supplier.Id, supplier.SupplierCode, supplier.SupplierName,
            receipts.Where(r => r.Outstanding > 0m).ToList(),
            recent.Select(p => new MadePayment(p.Id, p.PaymentNumber, calendar.ToLocalTime(p.PaidAt), p.Method, p.Amount, p.Status)).ToList(),
            receipts.Where(r => r.Outstanding < 0m).Sum(r => -r.Outstanding));
    }

    /// <summary>What the shop owes each supplier (for lists); suppliers owed nothing are left out. Empty without balances.view.</summary>
    public async Task<IReadOnlyDictionary<int, decimal>> PayablesAsync(IReadOnlyCollection<int> supplierIds, CancellationToken cancellationToken = default)
    {
        if (!currentUser.HasPermission(Permissions.Finance.BalancesView))
        {
            return new Dictionary<int, decimal>();
        }

        // Summed in memory: SQLite can't SUM decimals.
        var receipts = await db.GoodsReceipts.AsNoTracking().Where(g => supplierIds.Contains(g.SupplierId))
            .Select(g => new { g.SupplierId, g.AcceptedTotal, g.PaidAmount, g.ReturnedAmount }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return receipts.GroupBy(r => r.SupplierId)
            .Select(g => (g.Key, Owed: g.Sum(r => r.AcceptedTotal - r.ReturnedAmount - r.PaidAmount)))
            .Where(x => x.Owed > 0m)
            .ToDictionary(x => x.Key, x => x.Owed);
    }

    public async Task<Result<SupplierPaid>> PayAsync(int supplierId, SupplierPaymentRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!currentUser.HasPermission(Permissions.Finance.SupplierPaymentsCreate))
        {
            return Fail(SupplierPaymentErrors.Forbidden, "Only a manager can pay suppliers.");
        }

        if (!await db.Suppliers.IgnoreQueryFilters().AnyAsync(s => s.Id == supplierId, cancellationToken).ConfigureAwait(false))
        {
            return Fail(SupplierPaymentErrors.NotFound, "That supplier doesn't exist.");
        }

        if (request.Amount <= 0m || decimal.Round(request.Amount, 2) != request.Amount)
        {
            return Fail("payment.amount", "Enter an amount above ৳0, in taka and paisa.");
        }

        var all = await OpenReceiptsAsync(supplierId, cancellationToken).ConfigureAwait(false);
        // A credit from purchase returns (receipts with more returned than still owed) lowers what can be paid in total.
        var net = Math.Max(0m, all.Sum(r => r.Outstanding));
        var open = all.Where(r => r.Outstanding > 0m).ToList();
        if (request.GoodsReceiptId is { } receiptId)
        {
            open = open.Where(r => r.GoodsReceiptId == receiptId).ToList();
        }

        var owed = Math.Min(open.Sum(r => r.Outstanding), net);
        if (owed == 0m)
        {
            return Fail(SupplierPaymentErrors.NothingOwed, request.GoodsReceiptId is null ? "Nothing is owed to this supplier." : "Nothing is owed on that receipt.");
        }

        if (request.Amount > owed)
        {
            return Fail(SupplierPaymentErrors.TooMuch, $"Only ৳{owed:N2} is owed{(request.GoodsReceiptId is null ? "" : " on that receipt")}. Pay that much or less.");
        }

        var isCash = await db.PaymentMethods.AsNoTracking().Where(m => m.Id == request.PaymentMethodId)
            .Select(m => (bool?)m.IsCash).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? false;
        int? session = null;
        if (isCash && currentUser.EmployeeId is { } employeeId)
        {
            session = await db.CashRegisterSessions.AsNoTracking()
                .Where(s => s.OpenedByEmployeeId == employeeId && s.Status == CashRegisterSessionStatus.Open)
                .Select(s => (int?)s.Id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (session is { } sessionId && await registers.ExpectedCashInOpenSessionAsync(sessionId, cancellationToken).ConfigureAwait(false) is { } inDrawer
                && inDrawer < request.Amount)
            {
                return Fail(SupplierPaymentErrors.NotEnoughCash,
                    $"Your register should hold only ৳{inDrawer:N2}, less than ৳{request.Amount:N2}. Pay less from the till, or close the register and record the cash as paid from the office.");
            }
        }

        // Oldest receipts first; each takes what it still owes until the money runs out.
        var allocations = new List<AllocationRequest>();
        var left = request.Amount;
        foreach (var receipt in open)
        {
            if (left == 0m)
            {
                break;
            }

            var share = Math.Min(left, receipt.Outstanding);
            allocations.Add(new AllocationRequest(AllocationTarget.GoodsReceipt, receipt.GoodsReceiptId, share));
            left -= share;
        }

        var posted = await payments.PostAsync(new PaymentRequest(PaymentDirection.Outbound, request.PaymentMethodId, request.Amount, allocations,
            request.Reference, null, supplierId, session, request.Notes), cancellationToken).ConfigureAwait(false);
        if (posted.IsFailure)
        {
            return Result<SupplierPaid>.Fail(posted.Errors[0]);
        }

        var numbers = open.ToDictionary(r => r.GoodsReceiptId, r => r.GrnNumber);
        return Result<SupplierPaid>.Success(new SupplierPaid(posted.Value.Id, posted.Value.PaymentNumber, session is not null,
            allocations.Select(a => (numbers[a.TargetId], a.Amount)).ToList()));
    }

    /// <summary>Goods received (owed) and payments (paid), with a running balance that ends at what is payable.</summary>
    public async Task<SupplierStatement?> StatementAsync(int supplierId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken = default)
    {
        if (!currentUser.HasPermission(Permissions.Finance.BalancesView))
        {
            return null;
        }

        var supplier = await db.Suppliers.IgnoreQueryFilters().AsNoTracking().Where(s => s.Id == supplierId)
            .Select(s => new { s.Id, s.SupplierCode, s.SupplierName }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (supplier is null)
        {
            return null;
        }

        var receipts = await db.GoodsReceipts.AsNoTracking().Where(g => g.SupplierId == supplierId)
            .Select(g => new { g.Id, g.GrnNumber, g.ReceivedAt, g.AcceptedTotal, g.SupplierInvoiceNumber, PoNumber = g.PurchaseOrder!.PoNumber })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var moneys = await db.Payments.AsNoTracking().Where(p => p.SupplierId == supplierId && p.Status == PaymentStatus.Posted)
            .Select(p => new
            {
                p.PaymentNumber, p.PaidAt, p.Direction, p.Amount, Method = p.PaymentMethod!.Name,
                Receipts = p.Allocations.Where(a => a.GoodsReceipt != null).Select(a => new { a.GoodsReceiptId, a.GoodsReceipt!.GrnNumber }).ToList(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var raw = new List<(DateTime At, int Order, SupplierStatementEntryKind Kind, string Document, string Description, decimal Owed, decimal Paid, int? ReceiptId)>();
        foreach (var r in receipts)
        {
            raw.Add((r.ReceivedAt, 0, SupplierStatementEntryKind.GoodsReceived, r.GrnNumber,
                $"Goods received on {r.PoNumber}{(r.SupplierInvoiceNumber is null ? "" : $", their invoice {r.SupplierInvoiceNumber}")}", r.AcceptedTotal, 0m, r.Id));
        }

        foreach (var p in moneys)
        {
            var grns = string.Join(", ", p.Receipts.Select(r => r.GrnNumber));
            var receiptId = p.Receipts.Count == 1 ? p.Receipts[0].GoodsReceiptId : null;
            raw.Add(p.Direction == PaymentDirection.Outbound
                ? (p.PaidAt, 1, SupplierStatementEntryKind.Payment, p.PaymentNumber, $"{p.Method} paid{(grns.Length == 0 ? "" : $" for {grns}")}", 0m, p.Amount, receiptId)
                : (p.PaidAt, 1, SupplierStatementEntryKind.Refund, p.PaymentNumber, $"{p.Method} refunded by the supplier", p.Amount, 0m, receiptId));
        }

        var returns = await db.PurchaseReturns.AsNoTracking()
            .Where(r => r.SupplierId == supplierId && r.ApprovedAt != null && r.CreditAmount > 0m
                && (r.Status == PurchaseReturnStatus.Approved || r.Status == PurchaseReturnStatus.Dispatched))
            .Select(r => new { r.ReturnNumber, r.ApprovedAt, r.CreditAmount, r.GoodsReceiptId, r.GoodsReceipt!.GrnNumber })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var r in returns)
        {
            raw.Add((r.ApprovedAt!.Value, 2, SupplierStatementEntryKind.Return, r.ReturnNumber, $"Goods returned from {r.GrnNumber}", 0m, r.CreditAmount, r.GoodsReceiptId));
        }

        var end = to ?? calendar.Today;
        var ordered = raw.Select(r => (Row: r, Local: calendar.ToLocalTime(r.At))).OrderBy(r => r.Row.At).ThenBy(r => r.Row.Order).ToList();
        var opening = ordered.Where(r => from is { } f && DateOnly.FromDateTime(r.Local) < f).Sum(r => r.Row.Owed - r.Row.Paid);
        var balance = opening;
        var entries = new List<SupplierStatementEntry>();
        foreach (var (row, local) in ordered.Where(r => (from is not { } f || DateOnly.FromDateTime(r.Local) >= f) && DateOnly.FromDateTime(r.Local) <= end))
        {
            balance += row.Owed - row.Paid;
            entries.Add(new SupplierStatementEntry(local, row.Kind, row.Document, row.Description, row.Owed, row.Paid, balance, row.ReceiptId));
        }

        return new SupplierStatement(supplier.Id, supplier.SupplierCode, supplier.SupplierName, from, end, opening, entries);
    }

    /// <summary>A voucher for one of the supplier's outbound payments, or null when it isn't theirs or the user can't see balances.</summary>
    public async Task<SupplierPaymentVoucher?> VoucherAsync(int supplierId, int paymentId, CancellationToken cancellationToken = default)
    {
        if (!currentUser.HasPermission(Permissions.Finance.BalancesView))
        {
            return null;
        }

        var p = await db.Payments.AsNoTracking()
            .Where(x => x.Id == paymentId && x.SupplierId == supplierId && x.Direction == PaymentDirection.Outbound)
            .Select(x => new
            {
                x.Id, x.PaymentNumber, x.PaidAt, Method = x.PaymentMethod!.Name, x.TransactionReference, x.Amount, x.Status, x.ReceivedOrPaidById, x.Notes,
                x.Supplier!.SupplierCode, x.Supplier.SupplierName,
                Settled = x.Allocations.Where(a => a.GoodsReceipt != null).OrderBy(a => a.GoodsReceiptId)
                    .Select(a => new { a.GoodsReceipt!.GrnNumber, a.GoodsReceipt.SupplierInvoiceNumber, a.Amount }).ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (p is null)
        {
            return null;
        }

        var names = await userNames.GetAsync(p.ReceivedOrPaidById is null ? [] : [p.ReceivedOrPaidById], cancellationToken).ConfigureAwait(false);
        var payable = Math.Max(0m, (await OpenReceiptsAsync(supplierId, cancellationToken).ConfigureAwait(false)).Sum(r => r.Outstanding));
        return new SupplierPaymentVoucher(p.Id, p.PaymentNumber, calendar.ToLocalTime(p.PaidAt), p.Method, p.TransactionReference, p.Amount, p.Status,
            p.ReceivedOrPaidById is null ? null : names.GetValueOrDefault(p.ReceivedOrPaidById), p.Notes, p.SupplierCode, p.SupplierName,
            p.Settled.Select(s => (s.GrnNumber, s.SupplierInvoiceNumber, s.Amount)).ToList(), payable);
    }

    private async Task<List<OpenReceipt>> OpenReceiptsAsync(int supplierId, CancellationToken cancellationToken)
    {
        // Outstanding compared in memory: SQLite stores decimals as text, so no SQL comparison of two decimal columns.
        var rows = await db.GoodsReceipts.AsNoTracking().Where(g => g.SupplierId == supplierId)
            .OrderBy(g => g.ReceivedAt).ThenBy(g => g.Id)
            .Select(g => new { g.Id, g.GrnNumber, g.SupplierInvoiceNumber, g.ReceivedAt, g.AcceptedTotal, g.PaidAmount, g.ReturnedAmount })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Where(g => g.AcceptedTotal - g.ReturnedAmount - g.PaidAmount != 0m)
            .Select(g => new OpenReceipt(g.Id, g.GrnNumber, g.SupplierInvoiceNumber, calendar.ToLocalTime(g.ReceivedAt), g.AcceptedTotal, g.PaidAmount, g.ReturnedAmount)).ToList();
    }

    private static Result<SupplierPaid> Fail(string code, string message) => Result<SupplierPaid>.Fail(code, message);
}
