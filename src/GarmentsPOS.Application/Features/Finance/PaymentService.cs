using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Finance;

/// <summary>
/// Posting and voiding payments (FIN-01; docs/DATABASE_DESIGN.md §3.6, rule R8 partial settlement). A payment is
/// split across the documents it settles; each allocation may not exceed what is still outstanding on its document,
/// and the allocations add up to the payment. Documents keep a paid-amount cache with a version token, so two payments
/// racing for the same document can't both settle it (the loser gets a concurrency conflict). Everything is written in
/// one transaction: the caller's if it has one (checkout, POS-04), otherwise this service's own.
/// </summary>
public sealed class PaymentService(
    IApplicationDbContext db,
    IDocumentNumberGenerator numbers,
    ICurrentUser currentUser,
    IClock clock,
    IBusinessCalendar calendar,
    IUserNames userNames)
{
    private static readonly Error NotFound = new("payment.not_found", "That payment doesn't exist.");

    public async Task<Result<PostedPayment>> PostAsync(PaymentRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await ValidateAsync(request, cancellationToken).ConfigureAwait(false) is { } error)
        {
            return Result<PostedPayment>.Fail(error);
        }

        var ownTransaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false)
            : null;
        await using (ownTransaction)
        {
            var payment = new Payment
            {
                PaymentNumber = await numbers.NextAsync(DocumentType.Payment, cancellationToken).ConfigureAwait(false),
                Direction = request.Direction,
                PaymentMethodId = request.PaymentMethodId,
                Amount = request.Amount,
                PaidAt = clock.UtcNow,
                BusinessDate = calendar.Today,
                TransactionReference = Clean(request.TransactionReference),
                CustomerId = request.CustomerId,
                SupplierId = request.SupplierId,
                CashRegisterSessionId = request.CashRegisterSessionId,
                Notes = Clean(request.Notes),
                ReceivedOrPaidById = currentUser.UserId,
            };

            // Load every settled document inside the transaction, in id order like stock lines, then check again on
            // these rows: payments that queued behind this one (the document-number lock serialises them) see what the
            // earlier ones settled, and the version token catches any payment that loaded the same row at once.
            var documents = await LoadDocumentsAsync(request.Allocations, request.Direction, tracked: true, cancellationToken).ConfigureAwait(false);
            foreach (var allocation in request.Allocations)
            {
                var document = documents[(allocation.Target, allocation.TargetId)];
                if (allocation.Amount > document.Outstanding)
                {
                    return Result<PostedPayment>.Fail("payment.over_settled", document.Outstanding == 0m
                        ? $"{document.Number} has just been settled in full by someone else."
                        : $"Only ৳{document.Outstanding:N2} is still outstanding on {document.Number} now (someone else just paid part of it).");
                }
            }

            foreach (var allocation in request.Allocations.OrderBy(a => a.Target).ThenBy(a => a.TargetId))
            {
                documents[(allocation.Target, allocation.TargetId)].Apply(allocation.Amount);
                payment.Allocations.Add(allocation.Target switch
                {
                    AllocationTarget.Sale => new PaymentAllocation { SaleId = allocation.TargetId, Amount = allocation.Amount },
                    AllocationTarget.SalesReturn => new PaymentAllocation { SalesReturnId = allocation.TargetId, Amount = allocation.Amount },
                    _ => new PaymentAllocation { GoodsReceiptId = allocation.TargetId, Amount = allocation.Amount },
                });
            }

            db.Payments.Add(payment);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            if (ownTransaction is not null)
            {
                await ownTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            return Result<PostedPayment>.Success(new PostedPayment(payment.Id, payment.PaymentNumber));
        }
    }

    /// <summary>
    /// Voids a posted payment (needs <c>finance.payments.void</c>): the documents it settled become outstanding again.
    /// Nothing is deleted; the payment stays with its reason.
    /// </summary>
    public async Task<Result> VoidAsync(int id, Guid version, string? reason, CancellationToken cancellationToken = default)
    {
        if (!currentUser.HasPermission(Permissions.Finance.PaymentsVoid))
        {
            return Result.Fail("payment.forbidden", "Only a manager can void a payment.");
        }

        var cleanReason = Clean(reason);
        if (cleanReason is null || cleanReason.Length > Payment.NotesLength)
        {
            return Result.Fail("payment.reason", cleanReason is null
                ? "Say why the payment is being voided, for example \"Entered twice\"."
                : $"Use {Payment.NotesLength} characters or fewer for the reason.");
        }

        var payment = await db.Payments.Include(p => p.Allocations).SingleOrDefaultAsync(p => p.Id == id, cancellationToken).ConfigureAwait(false);
        if (payment is null)
        {
            return Result.Fail(NotFound);
        }

        if (payment.Status == PaymentStatus.Voided)
        {
            return Result.Fail("payment.voided", $"{payment.PaymentNumber} is already void.");
        }

        if (payment.Version != version)
        {
            return Result.Fail("payment.changed", "This payment changed while you were looking at it. Check it and try again.");
        }

        var allocations = payment.Allocations.Select(ToRequest).ToList();
        var documents = await LoadDocumentsAsync(allocations, payment.Direction, tracked: true, cancellationToken).ConfigureAwait(false);
        if (documents.Values.FirstOrDefault(d => d.IsCancelledSale) is { } cancelled)
        {
            return Result.Fail("payment.sale_cancelled", $"{cancelled.Number} was cancelled and its payments refunded, so this payment can't be voided.");
        }

        foreach (var allocation in allocations)
        {
            documents[(allocation.Target, allocation.TargetId)].Apply(-allocation.Amount);
        }

        payment.Status = PaymentStatus.Voided;
        payment.VoidedAt = clock.UtcNow;
        payment.VoidedById = currentUser.UserId;
        payment.VoidReason = cleanReason;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public async Task<PaymentDetails?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var p = await db.Payments.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id, x.PaymentNumber, x.Direction, MethodName = x.PaymentMethod!.Name, x.PaymentMethod.IsCash, x.Amount, x.PaidAt,
                x.TransactionReference,
                PartyName = x.Customer != null ? x.Customer.FullName : x.Supplier != null ? x.Supplier.SupplierName : null,
                x.CashRegisterSessionId, x.Notes, x.Status, x.ReceivedOrPaidById, x.VoidedAt, x.VoidedById, x.VoidReason, x.Version,
                Allocations = x.Allocations.OrderBy(a => a.Id)
                    .Select(a => new
                    {
                        a.GoodsReceiptId, a.SaleId, a.SalesReturnId,
                        Number = a.GoodsReceipt != null ? a.GoodsReceipt.GrnNumber
                            : a.Sale != null ? a.Sale.InvoiceNumber
                            : a.SalesReturn != null ? a.SalesReturn.ReturnNumber : null,
                        a.Amount,
                    }).ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (p is null)
        {
            return null;
        }

        var names = await userNames.GetAsync(new[] { p.ReceivedOrPaidById, p.VoidedById }.OfType<string>().ToList(), cancellationToken).ConfigureAwait(false);
        string? Name(string? userId) => userId is null ? null : names.GetValueOrDefault(userId);
        return new PaymentDetails(p.Id, p.PaymentNumber, p.Direction, p.MethodName, p.IsCash, p.Amount, calendar.ToLocalTime(p.PaidAt),
            p.TransactionReference, p.PartyName, p.CashRegisterSessionId, p.Notes, p.Status, Name(p.ReceivedOrPaidById),
            p.VoidedAt is { } voided ? calendar.ToLocalTime(voided) : null, Name(p.VoidedById), p.VoidReason, p.Version,
            p.Allocations.Select(a => a.SaleId is { } saleId
                ? new PaymentAllocationView(AllocationTarget.Sale, saleId, a.Number ?? "—", a.Amount)
                : a.SalesReturnId is { } returnId
                    ? new PaymentAllocationView(AllocationTarget.SalesReturn, returnId, a.Number ?? "—", a.Amount)
                    : new PaymentAllocationView(AllocationTarget.GoodsReceipt, a.GoodsReceiptId!.Value, a.Number ?? "—", a.Amount)).ToList());
    }

    /// <summary>What is still owed on a goods receipt (accepted value − posted payments).</summary>
    public async Task<decimal?> ReceiptOutstandingAsync(int goodsReceiptId, CancellationToken cancellationToken = default)
    {
        var receipt = await db.GoodsReceipts.AsNoTracking().Where(g => g.Id == goodsReceiptId)
            .Select(g => new { g.AcceptedTotal, g.PaidAmount, g.ReturnedAmount }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return receipt is null ? null : Math.Max(0m, receipt.AcceptedTotal - receipt.ReturnedAmount - receipt.PaidAmount);
    }

    /// <summary>What the shop owes a supplier: Σ outstanding on their receipts (purchase returns reduce it from RET-02).</summary>
    public async Task<decimal> SupplierPayableAsync(int supplierId, CancellationToken cancellationToken = default)
    {
        // Summed in memory: SQLite can't SUM decimals.
        var receipts = await db.GoodsReceipts.AsNoTracking().Where(g => g.SupplierId == supplierId)
            .Select(g => new { g.AcceptedTotal, g.PaidAmount, g.ReturnedAmount }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return receipts.Sum(r => r.AcceptedTotal - r.ReturnedAmount - r.PaidAmount);
    }

    /// <summary>Documents whose paid-amount cache differs from their posted allocations (for the health check).</summary>
    public async Task<IReadOnlyList<PaidAmountMismatch>> FindReceiptMismatchesAsync(CancellationToken cancellationToken = default)
    {
        // Refunds (money out against a sale) count negative: a sale's paid amount is what it kept.
        var posted = await db.PaymentAllocations.AsNoTracking().Where(a => a.Payment!.Status == PaymentStatus.Posted)
            .Select(a => new
            {
                a.GoodsReceiptId, a.SaleId, a.SalesReturnId,
                Amount = a.SaleId != null && a.Payment!.Direction == PaymentDirection.Outbound ? -a.Amount : a.Amount,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var toReceipts = posted.Where(a => a.GoodsReceiptId is not null).GroupBy(a => a.GoodsReceiptId!.Value).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));
        var toSales = posted.Where(a => a.SaleId is not null).GroupBy(a => a.SaleId!.Value).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));

        var receipts = await db.GoodsReceipts.AsNoTracking().Select(g => new { g.Id, g.PaidAmount }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var toReturns = posted.Where(a => a.SalesReturnId is not null).GroupBy(a => a.SalesReturnId!.Value).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));
        var sales = await db.Sales.AsNoTracking().Select(s => new { s.Id, s.PaidAmount, s.DueAmount, s.GrandTotal, s.Status, s.DueReducedByReturns }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var returns = await db.SalesReturns.AsNoTracking().Select(r => new { r.Id, r.RefundPaid }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return receipts.Where(r => r.PaidAmount != toReceipts.GetValueOrDefault(r.Id))
            .Select(r => new PaidAmountMismatch(AllocationTarget.GoodsReceipt, r.Id, r.PaidAmount, toReceipts.GetValueOrDefault(r.Id)))
            .Concat(sales.Where(x => x.PaidAmount != toSales.GetValueOrDefault(x.Id) || x.DueAmount != (x.Status == SaleStatus.Cancelled ? 0m : x.GrandTotal - x.PaidAmount - x.DueReducedByReturns))
                .Select(x => new PaidAmountMismatch(AllocationTarget.Sale, x.Id, x.PaidAmount, toSales.GetValueOrDefault(x.Id))))
            .Concat(returns.Where(x => x.RefundPaid != toReturns.GetValueOrDefault(x.Id))
                .Select(x => new PaidAmountMismatch(AllocationTarget.SalesReturn, x.Id, x.RefundPaid, toReturns.GetValueOrDefault(x.Id))))
            .ToList();
    }

    private async Task<Error?> ValidateAsync(PaymentRequest request, CancellationToken cancellationToken)
    {
        if (request.Amount <= 0m || decimal.Round(request.Amount, 2) != request.Amount || request.Amount > PaymentLimits.MaxAmount)
        {
            return new Error("payment.amount", "Enter an amount above ৳0, in taka and paisa.");
        }

        var method = await db.PaymentMethods.AsNoTracking().Where(m => m.Id == request.PaymentMethodId)
            .Select(m => new { m.Name, m.IsActive, m.IsCash, m.RequiresReference, m.IsInternal }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (method is not { IsActive: true } || (method.IsInternal && !request.AllowInternalMethod))
        {
            return new Error("payment.method", "Choose an active payment method.");
        }

        var reference = Clean(request.TransactionReference);
        if (reference is { Length: > Payment.ReferenceLength })
        {
            return new Error("payment.reference", $"Use {Payment.ReferenceLength} characters or fewer for the reference.");
        }

        if (method.RequiresReference)
        {
            if (reference is null)
            {
                return new Error("payment.reference", $"Enter the {method.Name} reference (slip number or transaction ID).");
            }

            var used = await db.Payments.AsNoTracking()
                .Where(p => p.PaymentMethodId == request.PaymentMethodId && p.TransactionReference == reference && p.Status == PaymentStatus.Posted)
                .Select(p => p.PaymentNumber).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (used is not null)
            {
                return new Error("payment.reference_used", $"{method.Name} reference {reference} is already recorded on {used}. Check the number.");
            }
        }

        if (request.CustomerId is not null && request.SupplierId is not null)
        {
            return new Error("payment.party", "A payment is either from a customer or to a supplier, not both.");
        }

        if (request.CustomerId is { } customerId && !await db.Customers.AnyAsync(c => c.Id == customerId, cancellationToken).ConfigureAwait(false))
        {
            return new Error("payment.party", "That customer doesn't exist.");
        }

        if (request.SupplierId is { } supplierId && !await db.Suppliers.AnyAsync(s => s.Id == supplierId, cancellationToken).ConfigureAwait(false))
        {
            return new Error("payment.party", "That supplier doesn't exist.");
        }

        if (request.CashRegisterSessionId is { } sessionId)
        {
            var session = await db.CashRegisterSessions.AsNoTracking().Where(s => s.Id == sessionId)
                .Select(s => new { s.Status, s.OpenedByEmployeeId }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            var refundThroughOthers = request.RefundThroughSaleRegister && request.Direction == PaymentDirection.Outbound
                && currentUser.HasPermission(Permissions.Sales.Cancel)
                && request.Allocations.All(a => a.Target == AllocationTarget.Sale)
                && await db.Sales.AnyAsync(s => request.Allocations.Select(a => a.TargetId).Contains(s.Id) && s.CashRegisterSessionId == sessionId, cancellationToken).ConfigureAwait(false);
            if (session is not { Status: CashRegisterSessionStatus.Open } || (session.OpenedByEmployeeId != currentUser.EmployeeId && !refundThroughOthers))
            {
                return new Error("payment.session", "Money can only go through your own open register. Open a register first.");
            }
        }

        return await AllocationErrorAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Error?> AllocationErrorAsync(PaymentRequest request, CancellationToken cancellationToken)
    {
        var allocations = request.Allocations;
        if (allocations.Count is 0 or > PaymentLimits.MaxAllocations)
        {
            return new Error("payment.allocations", "Say what the payment is for: at least one document to settle.");
        }

        if (allocations.Any(a => a.Amount <= 0m || decimal.Round(a.Amount, 2) != a.Amount))
        {
            return new Error("payment.allocations", "Each amount settled must be above ৳0, in taka and paisa.");
        }

        if (allocations.GroupBy(a => (a.Target, a.TargetId)).Any(g => g.Count() > 1))
        {
            return new Error("payment.allocations", "A document appears twice. Settle each one once.");
        }

        if (allocations.Sum(a => a.Amount) != request.Amount)
        {
            return new Error("payment.allocations", $"The amounts settled (৳{allocations.Sum(a => a.Amount):N2}) must add up to the payment (৳{request.Amount:N2}).");
        }

        var documents = await LoadDocumentsAsync(allocations, request.Direction, tracked: false, cancellationToken).ConfigureAwait(false);
        foreach (var allocation in allocations)
        {
            if (!documents.TryGetValue((allocation.Target, allocation.TargetId), out var document))
            {
                return new Error("payment.allocations", "One of the documents doesn't exist.");
            }

            if (document.PartyError(request) is { } partyError)
            {
                return partyError;
            }

            if (allocation.Amount > document.Outstanding)
            {
                return new Error("payment.over_settled", document.Outstanding == 0m
                    ? $"{document.Number} is already settled in full."
                    : $"Only ৳{document.Outstanding:N2} is still outstanding on {document.Number}, but ৳{allocation.Amount:N2} was entered.");
            }
        }

        return null;
    }

    /// <summary>The documents being settled, keyed by target and id; tracked ones can have their caches updated.</summary>
    private async Task<Dictionary<(AllocationTarget, int), SettledDocument>> LoadDocumentsAsync(
        IReadOnlyList<AllocationRequest> allocations, PaymentDirection direction, bool tracked, CancellationToken cancellationToken)
    {
        var result = new Dictionary<(AllocationTarget, int), SettledDocument>();
        var receiptIds = allocations.Where(a => a.Target == AllocationTarget.GoodsReceipt).Select(a => a.TargetId).ToList();
        if (receiptIds.Count > 0)
        {
            var receipts = tracked ? db.GoodsReceipts : db.GoodsReceipts.AsNoTracking();
            foreach (var receipt in await receipts.Where(g => receiptIds.Contains(g.Id)).OrderBy(g => g.Id).ToListAsync(cancellationToken).ConfigureAwait(false))
            {
                result[(AllocationTarget.GoodsReceipt, receipt.Id)] = new SettledDocument(
                    receipt.GrnNumber, Math.Max(0m, receipt.AcceptedTotal - receipt.ReturnedAmount - receipt.PaidAmount), amount => receipt.PaidAmount += amount,
                    request => request.Direction != PaymentDirection.Outbound || request.SupplierId != receipt.SupplierId
                        ? new Error("payment.allocations", $"{receipt.GrnNumber} can only be settled by a payment to its own supplier.")
                        : null);
            }
        }

        var saleIds = allocations.Where(a => a.Target == AllocationTarget.Sale).Select(a => a.TargetId).ToList();
        if (saleIds.Count > 0)
        {
            var sales = tracked ? db.Sales : db.Sales.AsNoTracking();
            foreach (var sale in await sales.Where(s => saleIds.Contains(s.Id)).OrderBy(s => s.Id).ToListAsync(cancellationToken).ConfigureAwait(false))
            {
                // Money in settles what is due on a completed sale. Money out refunds a cancelled sale (POS-06): it may
                // return up to what was paid, and the due stays 0 because nothing is owed on a cancelled sale.
                result[(AllocationTarget.Sale, sale.Id)] = direction == PaymentDirection.Inbound
                    ? new SettledDocument(
                        sale.InvoiceNumber, sale.Status == SaleStatus.Completed ? sale.DueAmount : 0m,
                        amount =>
                        {
                            sale.PaidAmount += amount;
                            sale.DueAmount -= amount;
                        },
                        request => request.CustomerId != sale.CustomerId || request.SupplierId is not null
                            ? new Error("payment.allocations", $"{sale.InvoiceNumber} can only be settled by money received from its own customer.")
                            : null,
                        sale.Status == SaleStatus.Cancelled)
                    : new SettledDocument(
                        sale.InvoiceNumber, sale.Status == SaleStatus.Cancelled ? sale.PaidAmount : 0m,
                        amount => sale.PaidAmount -= amount,
                        request => request.CustomerId != sale.CustomerId || request.SupplierId is not null
                            ? new Error("payment.allocations", $"A refund for {sale.InvoiceNumber} goes back to its own customer.")
                            : sale.Status != SaleStatus.Cancelled
                                ? new Error("payment.allocations", $"{sale.InvoiceNumber} isn't cancelled. Money goes back to a customer through a return.")
                                : null,
                        sale.Status == SaleStatus.Cancelled);
            }
        }

        var returnIds = allocations.Where(a => a.Target == AllocationTarget.SalesReturn).Select(a => a.TargetId).ToList();
        if (returnIds.Count > 0)
        {
            // Money out only: a completed return's refund, up to what is still to be paid back (RET-01).
            var returns = tracked ? db.SalesReturns : db.SalesReturns.AsNoTracking();
            foreach (var r in await returns.Where(x => returnIds.Contains(x.Id)).OrderBy(x => x.Id).ToListAsync(cancellationToken).ConfigureAwait(false))
            {
                result[(AllocationTarget.SalesReturn, r.Id)] = new SettledDocument(
                    r.ReturnNumber,
                    direction == PaymentDirection.Outbound && r.Status == SalesReturnStatus.Completed ? r.MoneyRefund - r.RefundPaid : 0m,
                    amount => r.RefundPaid += amount,
                    request => request.Direction != PaymentDirection.Outbound || request.CustomerId != r.CustomerId || request.SupplierId is not null
                        ? new Error("payment.allocations", $"{r.ReturnNumber} can only be refunded to its own customer.")
                        : null);
            }
        }

        return result;
    }

    private static AllocationRequest ToRequest(PaymentAllocation a) =>
        a.SaleId is { } saleId ? new AllocationRequest(AllocationTarget.Sale, saleId, a.Amount)
        : a.SalesReturnId is { } returnId ? new AllocationRequest(AllocationTarget.SalesReturn, returnId, a.Amount)
        : new AllocationRequest(AllocationTarget.GoodsReceipt, a.GoodsReceiptId!.Value, a.Amount);

    /// <summary>A document being settled: its number, what is outstanding, how to update its cache, and who may settle it.</summary>
    private sealed record SettledDocument(string Number, decimal Outstanding, Action<decimal> Apply, Func<PaymentRequest, Error?> PartyError, bool IsCancelledSale = false);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
