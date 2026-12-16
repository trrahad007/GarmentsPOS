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

            // Documents in id order, like stock lines, so concurrent payments touch rows in the same order.
            var receiptIds = request.Allocations.Where(a => a.Target == AllocationTarget.GoodsReceipt).Select(a => a.TargetId).ToList();
            var receipts = await db.GoodsReceipts.Where(g => receiptIds.Contains(g.Id)).OrderBy(g => g.Id)
                .ToDictionaryAsync(g => g.Id, cancellationToken).ConfigureAwait(false);
            // Check again on the rows just loaded inside the transaction: payments that queued behind this one (the
            // document-number lock serialises them) see the amounts the earlier ones settled. The version token then
            // catches any payment that loaded the same row at the same time.
            foreach (var allocation in request.Allocations)
            {
                var receipt = receipts[allocation.TargetId];
                var outstanding = receipt.AcceptedTotal - receipt.PaidAmount;
                if (allocation.Amount > outstanding)
                {
                    return Result<PostedPayment>.Fail("payment.over_settled", outstanding == 0m
                        ? $"{receipt.GrnNumber} has just been paid in full by someone else."
                        : $"Only ৳{outstanding:N2} is still owed on {receipt.GrnNumber} now (someone else just paid part of it).");
                }
            }

            foreach (var allocation in request.Allocations.OrderBy(a => a.Target).ThenBy(a => a.TargetId))
            {
                var receipt = receipts[allocation.TargetId];
                receipt.PaidAmount += allocation.Amount;
                payment.Allocations.Add(new PaymentAllocation { GoodsReceiptId = receipt.Id, Amount = allocation.Amount });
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

        var receiptIds = payment.Allocations.Where(a => a.GoodsReceiptId is not null).Select(a => a.GoodsReceiptId!.Value).ToList();
        var receipts = await db.GoodsReceipts.Where(g => receiptIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, cancellationToken).ConfigureAwait(false);
        foreach (var allocation in payment.Allocations.Where(a => a.GoodsReceiptId is not null))
        {
            receipts[allocation.GoodsReceiptId!.Value].PaidAmount -= allocation.Amount;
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
                    .Select(a => new { a.GoodsReceiptId, Number = a.GoodsReceipt == null ? null : a.GoodsReceipt.GrnNumber, a.Amount }).ToList(),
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
            p.Allocations.Select(a => new PaymentAllocationView(AllocationTarget.GoodsReceipt, a.GoodsReceiptId!.Value, a.Number ?? "—", a.Amount)).ToList());
    }

    /// <summary>What is still owed on a goods receipt (accepted value − posted payments).</summary>
    public async Task<decimal?> ReceiptOutstandingAsync(int goodsReceiptId, CancellationToken cancellationToken = default)
    {
        var receipt = await db.GoodsReceipts.AsNoTracking().Where(g => g.Id == goodsReceiptId)
            .Select(g => new { g.AcceptedTotal, g.PaidAmount }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return receipt is null ? null : receipt.AcceptedTotal - receipt.PaidAmount;
    }

    /// <summary>What the shop owes a supplier: Σ outstanding on their receipts (purchase returns reduce it from RET-02).</summary>
    public async Task<decimal> SupplierPayableAsync(int supplierId, CancellationToken cancellationToken = default)
    {
        // Summed in memory: SQLite can't SUM decimals.
        var receipts = await db.GoodsReceipts.AsNoTracking().Where(g => g.SupplierId == supplierId)
            .Select(g => new { g.AcceptedTotal, g.PaidAmount }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return receipts.Sum(r => r.AcceptedTotal - r.PaidAmount);
    }

    /// <summary>Receipts whose paid-amount cache differs from their posted allocations (for the health check).</summary>
    public async Task<IReadOnlyList<PaidAmountMismatch>> FindReceiptMismatchesAsync(CancellationToken cancellationToken = default)
    {
        var cached = await db.GoodsReceipts.AsNoTracking().Select(g => new { g.Id, g.PaidAmount })
            .ToDictionaryAsync(g => g.Id, g => g.PaidAmount, cancellationToken).ConfigureAwait(false);
        var allocated = (await db.PaymentAllocations.AsNoTracking()
                .Where(a => a.GoodsReceiptId != null && a.Payment!.Status == PaymentStatus.Posted)
                .Select(a => new { a.GoodsReceiptId, a.Amount }).ToListAsync(cancellationToken).ConfigureAwait(false))
            .GroupBy(a => a.GoodsReceiptId!.Value).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));
        return cached.Where(c => c.Value != allocated.GetValueOrDefault(c.Key))
            .Select(c => new PaidAmountMismatch(c.Key, c.Value, allocated.GetValueOrDefault(c.Key))).ToList();
    }

    private async Task<Error?> ValidateAsync(PaymentRequest request, CancellationToken cancellationToken)
    {
        if (request.Amount <= 0m || decimal.Round(request.Amount, 2) != request.Amount || request.Amount > PaymentLimits.MaxAmount)
        {
            return new Error("payment.amount", "Enter an amount above ৳0, in taka and paisa.");
        }

        var method = await db.PaymentMethods.AsNoTracking().Where(m => m.Id == request.PaymentMethodId)
            .Select(m => new { m.Name, m.IsActive, m.IsCash, m.RequiresReference }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (method is not { IsActive: true })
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
            if (session is not { Status: CashRegisterSessionStatus.Open } || session.OpenedByEmployeeId != currentUser.EmployeeId)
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

        var receiptIds = allocations.Where(a => a.Target == AllocationTarget.GoodsReceipt).Select(a => a.TargetId).ToList();
        var receipts = await db.GoodsReceipts.AsNoTracking().Where(g => receiptIds.Contains(g.Id))
            .Select(g => new { g.Id, g.GrnNumber, g.SupplierId, g.AcceptedTotal, g.PaidAmount })
            .ToDictionaryAsync(g => g.Id, cancellationToken).ConfigureAwait(false);
        foreach (var allocation in allocations)
        {
            if (!receipts.TryGetValue(allocation.TargetId, out var receipt))
            {
                return new Error("payment.allocations", "One of the documents doesn't exist.");
            }

            if (request.Direction != PaymentDirection.Outbound || request.SupplierId != receipt.SupplierId)
            {
                return new Error("payment.allocations", $"{receipt.GrnNumber} can only be settled by a payment to its own supplier.");
            }

            var outstanding = receipt.AcceptedTotal - receipt.PaidAmount;
            if (allocation.Amount > outstanding)
            {
                return new Error("payment.over_settled", outstanding == 0m
                    ? $"{receipt.GrnNumber} is already paid in full."
                    : $"Only ৳{outstanding:N2} is still owed on {receipt.GrnNumber}, but ৳{allocation.Amount:N2} was entered.");
            }
        }

        return null;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
