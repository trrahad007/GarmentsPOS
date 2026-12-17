using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Finance;

public static class DueCollectionErrors
{
    public const string Forbidden = "dues.forbidden";
    public const string NotFound = "dues.not_found";
    public const string NothingDue = "dues.nothing_due";
    public const string TooMuch = "dues.too_much";
    public const string NoRegister = "dues.no_register";
}

/// <summary>
/// Customer accounts (FIN-02; docs/BUSINESS_WORKFLOWS.md §2 "Collecting a due later"): what a customer owes, collecting
/// it, and their statement. A collection is one inbound payment through <see cref="PaymentService"/>, split across the
/// customer's unpaid invoices oldest first (or one chosen invoice). Cash goes through the collector's own open register.
/// </summary>
public sealed class CustomerAccountService(
    IApplicationDbContext db,
    PaymentService payments,
    ICurrentUser currentUser,
    IBusinessCalendar calendar,
    IUserNames userNames)
{
    public async Task<CustomerAccount?> GetAccountAsync(int customerId, CancellationToken cancellationToken = default)
    {
        var customer = await db.Customers.AsNoTracking().Where(c => c.Id == customerId)
            .Select(c => new { c.Id, c.CustomerCode, c.FullName, c.Phone, c.IsActive, c.CreditLimit })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (customer is null)
        {
            return null;
        }

        return new CustomerAccount(customer.Id, customer.CustomerCode, customer.FullName, customer.Phone, customer.IsActive,
            customer.CreditLimit, await OpenInvoicesAsync(customerId, cancellationToken).ConfigureAwait(false),
            await RecentPaymentsAsync(customerId, cancellationToken).ConfigureAwait(false));
    }

    public const int RecentPaymentCount = 10;

    private async Task<IReadOnlyList<ReceivedPayment>> RecentPaymentsAsync(int customerId, CancellationToken cancellationToken)
    {
        var rows = await db.Payments.AsNoTracking()
            .Where(p => p.CustomerId == customerId && p.Direction == PaymentDirection.Inbound)
            .OrderByDescending(p => p.PaidAt).ThenByDescending(p => p.Id).Take(RecentPaymentCount)
            .Select(p => new { p.Id, p.PaymentNumber, p.PaidAt, Method = p.PaymentMethod!.Name, p.Amount, p.Status })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(p => new ReceivedPayment(p.Id, p.PaymentNumber, calendar.ToLocalTime(p.PaidAt), p.Method, p.Amount, p.Status)).ToList();
    }

    /// <summary>What each customer owes (for lists); customers with nothing due are left out.</summary>
    public async Task<IReadOnlyDictionary<int, decimal>> DuesAsync(IReadOnlyCollection<int> customerIds, CancellationToken cancellationToken = default)
    {
        // Summed in memory: SQLite can't SUM decimals.
        var dues = await db.Sales.AsNoTracking()
            .Where(s => s.CustomerId != null && customerIds.Contains(s.CustomerId.Value) && s.Status == SaleStatus.Completed && s.DueAmount > 0m)
            .Select(s => new { CustomerId = s.CustomerId!.Value, s.DueAmount })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return dues.GroupBy(d => d.CustomerId).ToDictionary(g => g.Key, g => g.Sum(d => d.DueAmount));
    }

    /// <summary>Receives money against the customer's dues (needs <c>customers.dues.collect</c>).</summary>
    public async Task<Result<DueCollected>> CollectAsync(int customerId, DueCollectionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!currentUser.HasPermission(Permissions.Sales.DuesCollect))
        {
            return Fail(DueCollectionErrors.Forbidden, "You can't collect customer dues.");
        }

        if (!await db.Customers.AnyAsync(c => c.Id == customerId, cancellationToken).ConfigureAwait(false))
        {
            return Fail(DueCollectionErrors.NotFound, "That customer doesn't exist.");
        }

        if (request.Amount <= 0m || decimal.Round(request.Amount, 2) != request.Amount)
        {
            return Fail("payment.amount", "Enter an amount above ৳0, in taka and paisa.");
        }

        var open = await OpenInvoicesAsync(customerId, cancellationToken).ConfigureAwait(false);
        if (request.SaleId is { } saleId)
        {
            open = open.Where(i => i.SaleId == saleId).ToList();
        }

        var due = open.Sum(i => i.DueAmount);
        if (due == 0m)
        {
            return Fail(DueCollectionErrors.NothingDue, request.SaleId is null ? "This customer owes nothing." : "Nothing is due on that invoice.");
        }

        if (request.Amount > due)
        {
            return Fail(DueCollectionErrors.TooMuch, $"Only ৳{due:N2} is due{(request.SaleId is null ? "" : " on that invoice")}. Collect that much or less.");
        }

        var method = await db.PaymentMethods.AsNoTracking().Where(m => m.Id == request.PaymentMethodId)
            .Select(m => new { m.IsCash }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var session = currentUser.EmployeeId is { } employeeId
            ? await db.CashRegisterSessions.AsNoTracking()
                .Where(s => s.OpenedByEmployeeId == employeeId && s.Status == CashRegisterSessionStatus.Open)
                .Select(s => (int?)s.Id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            : null;
        if (method is { IsCash: true } && session is null)
        {
            return Fail(DueCollectionErrors.NoRegister, "Open your cash register first: the cash goes into your drawer.");
        }

        // Oldest invoices first; each takes what it still owes until the money runs out.
        var allocations = new List<AllocationRequest>();
        var left = request.Amount;
        foreach (var invoice in open)
        {
            if (left == 0m)
            {
                break;
            }

            var share = Math.Min(left, invoice.DueAmount);
            allocations.Add(new AllocationRequest(AllocationTarget.Sale, invoice.SaleId, share));
            left -= share;
        }

        var posted = await payments.PostAsync(new PaymentRequest(PaymentDirection.Inbound, request.PaymentMethodId, request.Amount, allocations,
            request.Reference, customerId, null, session, request.Notes), cancellationToken).ConfigureAwait(false);
        if (posted.IsFailure)
        {
            return Result<DueCollected>.Fail(posted.Errors[0]);
        }

        var numbers = open.ToDictionary(i => i.SaleId, i => i.InvoiceNumber);
        return Result<DueCollected>.Success(new DueCollected(posted.Value.Id, posted.Value.PaymentNumber,
            allocations.Select(a => (numbers[a.TargetId], a.Amount)).ToList()));
    }

    /// <summary>
    /// The customer's statement: sales (debit), payments (credit), cancellations (credit) and refunds (debit), with a
    /// running balance. The closing balance equals what the customer owes on completed sales.
    /// </summary>
    public async Task<CustomerStatement?> StatementAsync(int customerId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken = default)
    {
        var customer = await db.Customers.AsNoTracking().Where(c => c.Id == customerId)
            .Select(c => new { c.Id, c.CustomerCode, c.FullName, c.Phone })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (customer is null)
        {
            return null;
        }

        var sales = await db.Sales.AsNoTracking().Where(s => s.CustomerId == customerId)
            .Select(s => new { s.Id, s.InvoiceNumber, s.SaleAt, s.GrandTotal, s.Status, s.CancelledAt, s.CancellationReason, Items = s.Lines.Sum(l => l.Quantity) })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var moneys = await db.Payments.AsNoTracking()
            .Where(p => p.CustomerId == customerId && p.Status == PaymentStatus.Posted)
            .Select(p => new
            {
                p.PaymentNumber, p.PaidAt, p.Direction, p.Amount, Method = p.PaymentMethod!.Name, p.TransactionReference,
                Invoices = p.Allocations.Where(a => a.Sale != null).Select(a => new { a.SaleId, a.Sale!.InvoiceNumber }).ToList(),
                Returns = p.Allocations.Where(a => a.SalesReturn != null).Select(a => a.SalesReturn!.ReturnNumber).ToList(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var raw = new List<(DateTime At, int Order, StatementEntryKind Kind, string Document, string Description, decimal Debit, decimal Credit, int? SaleId)>();
        foreach (var s in sales)
        {
            raw.Add((s.SaleAt, 0, StatementEntryKind.Sale, s.InvoiceNumber, $"Sale, {s.Items} item{(s.Items == 1 ? "" : "s")}", s.GrandTotal, 0m, s.Id));
            if (s.Status == SaleStatus.Cancelled && s.CancelledAt is { } cancelledAt)
            {
                raw.Add((cancelledAt, 2, StatementEntryKind.Cancellation, s.InvoiceNumber, $"Sale cancelled{(s.CancellationReason is null ? "" : $": {s.CancellationReason}")}", 0m, s.GrandTotal, s.Id));
            }
        }

        foreach (var p in moneys)
        {
            var invoices = string.Join(", ", p.Invoices.Select(i => i.InvoiceNumber).Concat(p.Returns));
            var saleId = p.Invoices.Count == 1 ? p.Invoices[0].SaleId : null;
            raw.Add(p.Direction == PaymentDirection.Inbound
                ? (p.PaidAt, 1, StatementEntryKind.Payment, p.PaymentNumber, $"{p.Method} received{(invoices.Length == 0 ? "" : $" for {invoices}")}", 0m, p.Amount, saleId)
                : (p.PaidAt, 3, StatementEntryKind.Refund, p.PaymentNumber, $"{p.Method} refunded{(invoices.Length == 0 ? "" : $" for {invoices}")}", p.Amount, 0m, saleId));
        }

        var returns = await db.SalesReturns.AsNoTracking()
            .Where(r => r.CustomerId == customerId && r.Status == SalesReturnStatus.Completed && r.ApprovedAt != null)
            .Select(r => new { r.Id, r.ReturnNumber, r.ApprovedAt, r.RefundTotal, r.SaleId, r.Sale!.InvoiceNumber, Items = r.Lines.Sum(l => l.Quantity) })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var r in returns)
        {
            raw.Add((r.ApprovedAt!.Value, 2, StatementEntryKind.Return, r.ReturnNumber, $"Return of {r.Items} item{(r.Items == 1 ? "" : "s")} from {r.InvoiceNumber}", 0m, r.RefundTotal, r.SaleId));
        }

        var end = to ?? calendar.Today;
        var ordered = raw.Select(r => (Row: r, Local: calendar.ToLocalTime(r.At))).OrderBy(r => r.Row.At).ThenBy(r => r.Row.Order).ToList();
        var opening = ordered.Where(r => from is { } f && DateOnly.FromDateTime(r.Local) < f).Sum(r => r.Row.Debit - r.Row.Credit);
        var balance = opening;
        var entries = new List<StatementEntry>();
        foreach (var (row, local) in ordered.Where(r => (from is not { } f || DateOnly.FromDateTime(r.Local) >= f) && DateOnly.FromDateTime(r.Local) <= end))
        {
            balance += row.Debit - row.Credit;
            entries.Add(new StatementEntry(local, row.Kind, row.Document, row.Description, row.Debit, row.Credit, balance, row.SaleId));
        }

        return new CustomerStatement(customer.Id, customer.CustomerCode, customer.FullName, customer.Phone, from, end, opening, entries);
    }

    /// <summary>A money receipt for one of the customer's posted payments, or null when it isn't theirs.</summary>
    public async Task<DueReceipt?> ReceiptAsync(int customerId, int paymentId, CancellationToken cancellationToken = default)
    {
        var p = await db.Payments.AsNoTracking()
            .Where(x => x.Id == paymentId && x.CustomerId == customerId && x.Direction == PaymentDirection.Inbound)
            .Select(x => new
            {
                x.Id, x.PaymentNumber, x.PaidAt, Method = x.PaymentMethod!.Name, x.TransactionReference, x.Amount, x.Status, x.ReceivedOrPaidById,
                x.Customer!.CustomerCode, x.Customer.FullName, x.Customer.Phone,
                Settled = x.Allocations.Where(a => a.Sale != null).OrderBy(a => a.SaleId).Select(a => new { a.Sale!.InvoiceNumber, a.Amount }).ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (p is null)
        {
            return null;
        }

        var names = await userNames.GetAsync(p.ReceivedOrPaidById is null ? [] : [p.ReceivedOrPaidById], cancellationToken).ConfigureAwait(false);
        var dueNow = (await OpenInvoicesAsync(customerId, cancellationToken).ConfigureAwait(false)).Sum(i => i.DueAmount);
        return new DueReceipt(p.Id, p.PaymentNumber, calendar.ToLocalTime(p.PaidAt), p.Method, p.TransactionReference, p.Amount, p.Status,
            p.ReceivedOrPaidById is null ? null : names.GetValueOrDefault(p.ReceivedOrPaidById), p.CustomerCode, p.FullName, p.Phone,
            p.Settled.Select(s => (s.InvoiceNumber, s.Amount)).ToList(), dueNow);
    }

    private async Task<List<OpenInvoice>> OpenInvoicesAsync(int customerId, CancellationToken cancellationToken)
    {
        var rows = await db.Sales.AsNoTracking()
            .Where(s => s.CustomerId == customerId && s.Status == SaleStatus.Completed && s.DueAmount > 0m)
            .OrderBy(s => s.SaleAt).ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.InvoiceNumber, s.SaleAt, s.GrandTotal, s.PaidAmount, s.DueAmount })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(s => new OpenInvoice(s.Id, s.InvoiceNumber, calendar.ToLocalTime(s.SaleAt), s.GrandTotal, s.PaidAmount, s.DueAmount)).ToList();
    }

    private static Result<DueCollected> Fail(string code, string message) => Result<DueCollected>.Fail(code, message);
}
