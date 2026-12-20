using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.Notifications;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Sales;

/// <summary>
/// Sales returns (RET-01; docs/BUSINESS_WORKFLOWS.md §3). Every return line points at the sale line it comes from and can't
/// exceed what is still returnable (sold − returned − waiting in pending returns). The refund is quantity × the line's net
/// unit price (its share of discounts and VAT), and returning the last units of a line refunds exactly what is left of the
/// line total. Inside the return window and under the refund limit a return completes at once; otherwise it waits for a
/// manager other than the person who took it. Completing, in one transaction: resellable goods back into stock at the sale's
/// cost, damaged goods held as rejections, the sale's returned quantities, the refund first reducing what is still due on
/// the sale, and the rest paid back by an outbound payment allocated to the return (cash from the completer's open register).
/// </summary>
public sealed class SalesReturnService(
    IApplicationDbContext db,
    IDocumentNumberGenerator numbers,
    StockService stock,
    PaymentService payments,
    CashRegisterService registers,
    NotificationService notifications,
    AppSettings settings,
    ICurrentUser currentUser,
    IClock clock,
    IBusinessCalendar calendar,
    IUserNames userNames)
{
    public const int MaxLines = 100;

    /// <summary>The id of the sale with this exact invoice number (returns may be taken for any sale, by its number).</summary>
    public async Task<int?> FindSaleAsync(string? invoiceNumber, CancellationToken cancellationToken = default)
    {
        var number = invoiceNumber?.Trim().ToUpperInvariant();
        return string.IsNullOrEmpty(number) || !currentUser.HasPermission(Permissions.Sales.ReturnsCreate)
            ? null
            : await db.Sales.AsNoTracking().Where(s => s.InvoiceNumber == number).Select(s => (int?)s.Id)
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What can still be returned from a sale; null without <c>sales.returns.create</c> or when the sale doesn't exist.</summary>
    public async Task<ReturnableSale?> GetReturnableAsync(int saleId, CancellationToken cancellationToken = default)
    {
        if (!currentUser.HasPermission(Permissions.Sales.ReturnsCreate))
        {
            return null;
        }

        var sale = await db.Sales.IgnoreQueryFilters().AsNoTracking().Where(s => s.Id == saleId)
            .Select(s => new
            {
                s.Id, s.InvoiceNumber, s.SaleAt, s.BusinessDate, CustomerName = s.Customer == null ? null : s.Customer.FullName,
                s.GrandTotal, s.PaidAmount, s.DueAmount, s.Status,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (sale is null)
        {
            return null;
        }

        var pending = await PendingQuantitiesAsync(saleId, null, cancellationToken).ConfigureAwait(false);
        var lines = await db.SaleLines.IgnoreQueryFilters().AsNoTracking().Where(l => l.SaleId == saleId).OrderBy(l => l.Id)
            .Select(l => new
            {
                l.Id, l.Variant!.Product!.Name, l.Variant.Sku, Color = l.Variant.Color!.Name, Size = l.Variant.Size!.Name,
                l.Quantity, l.QuantityReturned, l.NetUnitPrice,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var policy = await settings.GetReturnPolicyAsync(cancellationToken).ConfigureAwait(false);
        return new ReturnableSale(sale.Id, sale.InvoiceNumber, calendar.ToLocalTime(sale.SaleAt), sale.BusinessDate, sale.CustomerName,
            sale.GrandTotal, sale.PaidAmount, sale.DueAmount, sale.Status,
            lines.Select(l => new ReturnableLine(l.Id, l.Name, l.Sku, l.Color, l.Size, l.Quantity, l.QuantityReturned,
                pending.GetValueOrDefault(l.Id), l.NetUnitPrice)).ToList(),
            WithinWindow(sale.BusinessDate, policy.WindowDays), policy.AutoApproveLimit);
    }

    public async Task<Result<SalesReturnCreated>> CreateAsync(SalesReturnRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!currentUser.HasPermission(Permissions.Sales.ReturnsCreate))
        {
            return Fail(SalesReturnErrors.Forbidden, "You can't take returns.");
        }

        var reason = Clean(request.Reason);
        if (reason is null || reason.Length > SalesReturn.ReasonLength)
        {
            return Fail("return.reason", reason is null
                ? "Say why the goods are coming back, for example \"Wrong size\"."
                : $"Use {SalesReturn.ReasonLength} characters or fewer for the reason.");
        }

        var wanted = request.Lines.Where(l => l.Quantity != 0).ToList();
        if (wanted.Count == 0 || wanted.Count > MaxLines)
        {
            return Fail("return.lines", "Choose at least one item to return.");
        }

        if (wanted.Any(l => l.Quantity < 0) || wanted.GroupBy(l => l.SaleLineId).Any(g => g.Count() > 1))
        {
            return Fail("return.lines", "Enter each item once, with a quantity above 0.");
        }

        var reasonIds = wanted.Where(l => l.Condition == ReturnCondition.Damaged).Select(l => l.RejectionReasonId).ToList();
        if (reasonIds.Any(id => id is null))
        {
            return Fail("return.damage_reason", "Choose what is wrong with each damaged item.");
        }

        var activeReasons = await db.RejectionReasons.AsNoTracking().Where(r => r.IsActive).Select(r => r.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (reasonIds.Any(id => !activeReasons.Contains(id!.Value)))
        {
            return Fail("return.damage_reason", "Choose an active damage reason.");
        }

        // Joins the caller's transaction (an exchange) when there is one; otherwise owns its own.
        var ownTransaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false)
            : null;
        await using var transactionScope = ownTransaction;
        var transaction = db.Database.CurrentTransaction!;
        var sale = await db.Sales.Include(s => s.Lines).SingleOrDefaultAsync(s => s.Id == request.SaleId, cancellationToken).ConfigureAwait(false);
        if (sale is null)
        {
            return Fail(SalesReturnErrors.NotFound, "That sale doesn't exist.");
        }

        if (sale.Status != SaleStatus.Completed)
        {
            return Fail("return.sale", $"{sale.InvoiceNumber} was cancelled, so nothing can be returned from it.");
        }

        var priced = await PriceAsync(sale, wanted, null, cancellationToken).ConfigureAwait(false);
        if (priced.IsFailure)
        {
            return Result<SalesReturnCreated>.Fail(priced.Errors[0]);
        }

        var refundTotal = priced.Value.Sum(l => l.RefundAmount);
        var moneyEstimate = Math.Max(0m, refundTotal - sale.DueAmount);
        if (moneyEstimate > 0m && await RefundMethodErrorAsync(request.RefundPaymentMethodId, request.ExchangeCredit, cancellationToken).ConfigureAwait(false) is { } methodError)
        {
            return Result<SalesReturnCreated>.Fail(methodError);
        }

        var record = new SalesReturn
        {
            ReturnNumber = await numbers.NextAsync(DocumentType.SalesReturn, cancellationToken).ConfigureAwait(false),
            SaleId = sale.Id,
            CustomerId = sale.CustomerId,
            WarehouseId = sale.WarehouseId,
            ReturnAt = clock.UtcNow,
            BusinessDate = calendar.Today,
            Reason = reason,
            RefundTotal = refundTotal,
            RefundPaymentMethodId = moneyEstimate > 0m ? request.RefundPaymentMethodId : null,
            RefundReference = moneyEstimate > 0m ? Clean(request.RefundReference) : null,
            ProcessedById = currentUser.UserId,
        };
        record.Lines.AddRange(priced.Value);

        // Claim the sale's version: two returns racing for the same items can't both pass the returnable check.
        sale.Version = Guid.NewGuid();
        db.SalesReturns.Add(record);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var policy = await settings.GetReturnPolicyAsync(cancellationToken).ConfigureAwait(false);
        if (WithinWindow(sale.BusinessDate, policy.WindowDays) && refundTotal <= policy.AutoApproveLimit)
        {
            var completed = await CompleteAsync(record, sale, approvedBy: null, cancellationToken, request.ExchangeCredit).ConfigureAwait(false);
            if (completed.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return Result<SalesReturnCreated>.Fail(completed.Errors[0]);
            }
        }
        else
        {
            await notifications.QueueForRoleAsync(Roles.Manager, new NotificationMessage(
                $"Return {record.ReturnNumber} needs approval",
                $"৳{refundTotal:N2} back on {sale.InvoiceNumber}: {reason}",
                $"/Sales/Returns/{record.Id}", NotificationSeverity.Warning), cancellationToken).ConfigureAwait(false);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        if (ownTransaction is not null)
        {
            await ownTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return Result<SalesReturnCreated>.Success(new SalesReturnCreated(record.Id, record.ReturnNumber, record.Status, record.RefundTotal, record.MoneyRefund));
    }

    /// <summary>A manager approves a pending return (not their own): it completes now, with any cash from their register.</summary>
    public async Task<Result> ApproveAsync(int id, Guid version, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var loaded = await LoadPendingAsync(id, version, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Fail(loaded.Errors[0]);
        }

        var record = loaded.Value;
        var sale = await db.Sales.Include(s => s.Lines).SingleAsync(s => s.Id == record.SaleId, cancellationToken).ConfigureAwait(false);
        if (sale.Status != SaleStatus.Completed)
        {
            return Result.Fail("return.sale", $"{sale.InvoiceNumber} was cancelled, so this return can't go ahead. Reject it.");
        }

        var completed = await CompleteAsync(record, sale, currentUser.UserId, cancellationToken).ConfigureAwait(false);
        if (completed.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return completed;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public async Task<Result> RejectAsync(int id, Guid version, string? reason, CancellationToken cancellationToken = default)
    {
        var cleanReason = Clean(reason);
        if (cleanReason is null || cleanReason.Length > SalesReturn.ReasonLength)
        {
            return Result.Fail("return.reject_reason", cleanReason is null
                ? "Say why the return is turned down, so the counter can tell the customer."
                : $"Use {SalesReturn.ReasonLength} characters or fewer for the reason.");
        }

        var loaded = await LoadPendingAsync(id, version, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Fail(loaded.Errors[0]);
        }

        var record = loaded.Value;
        record.Status = SalesReturnStatus.Rejected;
        record.RejectedAt = clock.UtcNow;
        record.RejectedById = currentUser.UserId;
        record.RejectionReason = cleanReason;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public async Task<PagedResult<SalesReturnRow>> ListAsync(SalesReturnQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var returns = Visible();
        if (query.Status is { } status)
        {
            returns = returns.Where(r => r.Status == status);
        }

        var page = await returns.OrderByDescending(r => r.ReturnAt).ThenByDescending(r => r.Id)
            .Select(r => new
            {
                r.Id, r.ReturnNumber, r.ReturnAt, r.Sale!.InvoiceNumber, CustomerName = r.Customer == null ? null : r.Customer.FullName,
                Quantity = r.Lines.Sum(l => l.Quantity), r.RefundTotal, r.Status, r.ProcessedById,
            })
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);
        var names = await userNames.GetAsync(page.Items.Select(r => r.ProcessedById).OfType<string>().Distinct().ToList(), cancellationToken).ConfigureAwait(false);
        return new PagedResult<SalesReturnRow>(
            page.Items.Select(r => new SalesReturnRow(r.Id, r.ReturnNumber, calendar.ToLocalTime(r.ReturnAt), r.InvoiceNumber, r.CustomerName,
                r.Quantity, r.RefundTotal, r.Status, r.ProcessedById is null ? null : names.GetValueOrDefault(r.ProcessedById))).ToList(),
            page.Page, page.PageSize, page.TotalCount);
    }

    /// <summary>The return's details, or null when it doesn't exist or the user may not see it.</summary>
    public async Task<SalesReturnDetails?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var r = await Visible().Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id, x.ReturnNumber, x.ReturnAt, x.SaleId, x.Sale!.InvoiceNumber, x.CustomerId,
                CustomerName = x.Customer == null ? null : x.Customer.FullName, CustomerPhone = x.Customer == null ? null : x.Customer.Phone,
                x.Reason, x.Status, x.RefundTotal, x.DueReduced, x.MoneyRefund, x.RefundPaymentMethodId, x.ProcessedById, x.ApprovedById,
                x.ApprovedAt, x.RejectedById, x.RejectionReason, x.Version,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (r is null)
        {
            return null;
        }

        var method = r.RefundPaymentMethodId is { } methodId
            ? await db.PaymentMethods.AsNoTracking().Where(m => m.Id == methodId).Select(m => m.Name).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            : null;
        var lines = await db.SalesReturnLines.IgnoreQueryFilters().AsNoTracking().Where(l => l.SalesReturnId == id).OrderBy(l => l.Id)
            .Select(l => new SalesReturnLineDetails(l.SaleLine!.Variant!.Product!.Name, l.SaleLine.Variant.Sku, l.SaleLine.Variant.Color!.Name,
                l.SaleLine.Variant.Size!.Name, l.Quantity, l.Condition, l.RejectionReason == null ? null : l.RejectionReason.Name, l.RefundAmount))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var paid = await db.PaymentAllocations.AsNoTracking().Where(a => a.SalesReturnId == id).OrderBy(a => a.Id)
            .Select(a => new SalesReturnPayment(a.Payment!.PaymentNumber, a.Payment.PaymentMethod!.Name, a.Payment.PaymentMethod.IsCash,
                a.Amount, a.Payment.TransactionReference, a.Payment.Status))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var names = await userNames.GetAsync(new[] { r.ProcessedById, r.ApprovedById, r.RejectedById }.OfType<string>().Distinct().ToList(), cancellationToken).ConfigureAwait(false);
        string? Name(string? userId) => userId is null ? null : names.GetValueOrDefault(userId);
        var canDecide = r.Status == SalesReturnStatus.PendingApproval && currentUser.HasPermission(Permissions.Sales.ReturnsApprove)
            && r.ProcessedById != currentUser.UserId;
        return new SalesReturnDetails(r.Id, r.ReturnNumber, calendar.ToLocalTime(r.ReturnAt), r.SaleId, r.InvoiceNumber, r.CustomerId,
            r.CustomerName, r.CustomerPhone, r.Reason, r.Status, r.RefundTotal, r.DueReduced, r.MoneyRefund, method, Name(r.ProcessedById),
            Name(r.ApprovedById), r.ApprovedAt is { } approved ? calendar.ToLocalTime(approved) : null, Name(r.RejectedById), r.RejectionReason,
            canDecide, r.Version, lines, paid);
    }

    /// <summary>Active reasons for damaged goods (shared with goods receiving).</summary>
    public async Task<IReadOnlyList<(int Id, string Name)>> DamageReasonsAsync(CancellationToken cancellationToken = default)
    {
        var rows = await db.RejectionReasons.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(r => (r.Id, r.Name)).ToList();
    }

    /// <summary>Returns for one sale (shown on the invoice).</summary>
    public async Task<IReadOnlyList<SalesReturnRow>> ForSaleAsync(int saleId, CancellationToken cancellationToken = default)
    {
        var rows = await db.SalesReturns.AsNoTracking().Where(r => r.SaleId == saleId).OrderBy(r => r.ReturnAt)
            .Select(r => new { r.Id, r.ReturnNumber, r.ReturnAt, r.Sale!.InvoiceNumber, Quantity = r.Lines.Sum(l => l.Quantity), r.RefundTotal, r.Status })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(r => new SalesReturnRow(r.Id, r.ReturnNumber, calendar.ToLocalTime(r.ReturnAt), r.InvoiceNumber, null, r.Quantity,
            r.RefundTotal, r.Status, null)).ToList();
    }

    /// <summary>Holders of <c>sales.view.all</c> or <c>sales.returns.approve</c> see every return; others the ones they took.</summary>
    private IQueryable<SalesReturn> Visible()
    {
        var returns = db.SalesReturns.IgnoreQueryFilters().AsNoTracking();
        if (currentUser.HasPermission(Permissions.Sales.ViewAll) || currentUser.HasPermission(Permissions.Sales.ReturnsApprove))
        {
            return returns;
        }

        var me = currentUser.UserId;
        return currentUser.HasPermission(Permissions.Sales.ReturnsCreate) && me is not null
            ? returns.Where(r => r.ProcessedById == me)
            : returns.Where(_ => false);
    }

    private async Task<Result<SalesReturn>> LoadPendingAsync(int id, Guid version, CancellationToken cancellationToken)
    {
        if (!currentUser.HasPermission(Permissions.Sales.ReturnsApprove))
        {
            return Result<SalesReturn>.Fail(SalesReturnErrors.Forbidden, "Only a manager can approve or reject a return.");
        }

        var record = await db.SalesReturns.Include(r => r.Lines).SingleOrDefaultAsync(r => r.Id == id, cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            return Result<SalesReturn>.Fail(SalesReturnErrors.NotFound, "That return doesn't exist.");
        }

        if (record.Status != SalesReturnStatus.PendingApproval)
        {
            return Result<SalesReturn>.Fail("return.decided", $"{record.ReturnNumber} has already been {(record.Status == SalesReturnStatus.Completed ? "completed" : "rejected")}.");
        }

        if (record.ProcessedById == currentUser.UserId)
        {
            return Result<SalesReturn>.Fail(SalesReturnErrors.SelfApproval, "You took this return, so another manager has to decide it.");
        }

        return record.Version != version
            ? Result<SalesReturn>.Fail("return.changed", $"{record.ReturnNumber} changed while you were looking at it. Check it and try again.")
            : Result<SalesReturn>.Success(record);
    }

    /// <summary>
    /// Moves the goods and the money for a return inside the caller's transaction. The returnable quantities are checked
    /// again (other returns may have completed since this one was taken).
    /// </summary>
    private async Task<Result> CompleteAsync(SalesReturn record, Sale sale, string? approvedBy, CancellationToken cancellationToken, bool exchangeCredit = false)
    {
        var pending = await PendingQuantitiesAsync(sale.Id, record.Id, cancellationToken).ConfigureAwait(false);
        foreach (var line in record.Lines)
        {
            var saleLine = sale.Lines.Single(l => l.Id == line.SaleLineId);
            if (line.Quantity > saleLine.Quantity - saleLine.QuantityReturned - pending.GetValueOrDefault(line.SaleLineId))
            {
                return Result.Fail("return.quantity", "Some of these items have already been returned on another return. Check the invoice.");
            }
        }

        // The refund first clears what is still due on the sale; the rest goes back to the customer.
        var dueReduced = Math.Min(record.RefundTotal, sale.DueAmount);
        var money = record.RefundTotal - dueReduced;
        if (money > 0m && await RefundMethodErrorAsync(record.RefundPaymentMethodId, exchangeCredit, cancellationToken).ConfigureAwait(false) is { } methodError)
        {
            return Result.Fail(methodError);
        }

        var isCash = money > 0m && await db.PaymentMethods.AsNoTracking().Where(m => m.Id == record.RefundPaymentMethodId)
            .Select(m => m.IsCash).SingleAsync(cancellationToken).ConfigureAwait(false);
        int? session = null;
        if (isCash)
        {
            session = currentUser.EmployeeId is { } employeeId
                ? await db.CashRegisterSessions.AsNoTracking().Where(s => s.OpenedByEmployeeId == employeeId && s.Status == CashRegisterSessionStatus.Open)
                    .Select(s => (int?)s.Id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
                : null;
            if (session is null)
            {
                return Result.Fail(SalesReturnErrors.NoRegister, $"Open your cash register first: ৳{money:N2} cash goes back to the customer from your drawer.");
            }

            var inDrawer = await registers.ExpectedCashInOpenSessionAsync(session.Value, cancellationToken).ConfigureAwait(false) ?? 0m;
            if (inDrawer < money)
            {
                return Result.Fail("return.cash", $"Your drawer should hold only ৳{inDrawer:N2}, less than the ৳{money:N2} to pay back. Pay it another way or from a register with enough cash.");
            }
        }

        record.Status = SalesReturnStatus.Completed;
        record.ApprovedById = approvedBy;
        record.ApprovedAt = clock.UtcNow;
        record.DueReduced = dueReduced;
        record.MoneyRefund = money;
        sale.DueAmount -= dueReduced;
        sale.DueReducedByReturns += dueReduced;
        sale.ReturnedAmount += record.RefundTotal;
        foreach (var line in record.Lines)
        {
            sale.Lines.Single(l => l.Id == line.SaleLineId).QuantityReturned += line.Quantity;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var resellable = record.Lines.Where(l => l.Condition == ReturnCondition.Resellable).OrderBy(l => l.VariantId).ThenBy(l => l.Id).ToList();
        var variantIds = resellable.Select(l => l.VariantId).Distinct().ToList();
        var onHand = await db.StockBalances.Where(b => variantIds.Contains(b.VariantId))
            .GroupBy(b => b.VariantId).Select(g => new { VariantId = g.Key, Total = g.Sum(b => b.QuantityOnHand) })
            .ToDictionaryAsync(x => x.VariantId, x => x.Total, cancellationToken).ConfigureAwait(false);
        var variants = await db.ProductVariants.IgnoreQueryFilters().Where(v => variantIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, cancellationToken).ConfigureAwait(false);
        foreach (var line in resellable)
        {
            var variant = variants[line.VariantId];
            variant.AverageCost = AverageCost.Blend(onHand.GetValueOrDefault(line.VariantId), variant.AverageCost, line.Quantity, line.UnitCost);
            onHand[line.VariantId] = onHand.GetValueOrDefault(line.VariantId) + line.Quantity;
            var moved = await stock.IncreaseAsync(new StockMovement(line.VariantId, record.WarehouseId, line.Quantity, StockTransactionType.SalesReturn,
                StockSourceType.SalesReturn, record.Id, line.Id, line.UnitCost, record.ReturnNumber), cancellationToken).ConfigureAwait(false);
            if (moved.IsFailure)
            {
                return Result.Fail(moved.Errors[0]);
            }
        }

        foreach (var line in record.Lines.Where(l => l.Condition == ReturnCondition.Damaged))
        {
            db.Rejections.Add(new Rejection
            {
                VariantId = line.VariantId,
                WarehouseId = record.WarehouseId,
                SourceType = RejectionSource.SalesReturn,
                SourceId = record.Id,
                SourceLineId = line.Id,
                Quantity = line.Quantity,
                RejectionReasonId = line.RejectionReasonId!.Value,
                Notes = $"{record.ReturnNumber}: {record.Reason}",
                RejectedAt = clock.UtcNow,
            });
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (money > 0m)
        {
            var posted = await payments.PostAsync(new PaymentRequest(PaymentDirection.Outbound, record.RefundPaymentMethodId!.Value, money,
                [new AllocationRequest(AllocationTarget.SalesReturn, record.Id, money)],
                record.RefundReference, record.CustomerId, null, session, $"Refund for {record.ReturnNumber} ({sale.InvoiceNumber})",
                AllowInternalMethod: exchangeCredit),
                cancellationToken).ConfigureAwait(false);
            if (posted.IsFailure)
            {
                return Result.Fail(posted.Errors[0]);
            }
        }

        return Result.Success();
    }

    /// <summary>
    /// What a return would refund (for an exchange quote, RET-03): the money part after the sale's due is reduced first,
    /// and the due reduced. Nothing is saved.
    /// </summary>
    public async Task<Result<(decimal Money, decimal DueReduced)>> QuoteRefundAsync(int saleId, IReadOnlyList<ReturnLineRequest> lines, CancellationToken cancellationToken = default)
    {
        if (!currentUser.HasPermission(Permissions.Sales.ReturnsCreate))
        {
            return Result<(decimal, decimal)>.Fail(SalesReturnErrors.Forbidden, "You can't take returns.");
        }

        var wanted = lines.Where(l => l.Quantity != 0).ToList();
        if (wanted.Count == 0 || wanted.Any(l => l.Quantity < 0) || wanted.GroupBy(l => l.SaleLineId).Any(g => g.Count() > 1))
        {
            return Result<(decimal, decimal)>.Fail("return.lines", "Choose at least one item coming back, each once, with a quantity above 0.");
        }

        var sale = await db.Sales.AsNoTracking().Include(s => s.Lines).SingleOrDefaultAsync(s => s.Id == saleId, cancellationToken).ConfigureAwait(false);
        if (sale is null)
        {
            return Result<(decimal, decimal)>.Fail(SalesReturnErrors.NotFound, "That sale doesn't exist.");
        }

        if (sale.Status != SaleStatus.Completed)
        {
            return Result<(decimal, decimal)>.Fail("return.sale", $"{sale.InvoiceNumber} was cancelled, so nothing can be returned from it.");
        }

        var priced = await PriceAsync(sale, wanted, null, cancellationToken).ConfigureAwait(false);
        if (priced.IsFailure)
        {
            return Result<(decimal, decimal)>.Fail(priced.Errors[0]);
        }

        var refund = priced.Value.Sum(l => l.RefundAmount);
        var dueReduced = Math.Min(refund, sale.DueAmount);
        return Result<(decimal, decimal)>.Success((refund - dueReduced, dueReduced));
    }

    /// <summary>Prices the requested lines against the sale (returnable quantities, net unit prices) into return lines.</summary>
    private async Task<Result<List<SalesReturnLine>>> PriceAsync(Sale sale, IReadOnlyList<ReturnLineRequest> wanted, int? exceptReturnId, CancellationToken cancellationToken)
    {
        var pending = await PendingQuantitiesAsync(sale.Id, exceptReturnId, cancellationToken).ConfigureAwait(false);
        var earlier = await db.SalesReturnLines.AsNoTracking()
            .Where(l => l.SalesReturn!.SaleId == sale.Id && l.SalesReturn.Status != SalesReturnStatus.Rejected)
            .Select(l => new { l.SaleLineId, l.RefundAmount }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var lines = new List<SalesReturnLine>();
        foreach (var request in wanted)
        {
            var saleLine = sale.Lines.SingleOrDefault(l => l.Id == request.SaleLineId);
            if (saleLine is null)
            {
                return Result<List<SalesReturnLine>>.Fail("return.lines", "An item isn't on this invoice.");
            }

            var alreadyGone = saleLine.QuantityReturned + pending.GetValueOrDefault(saleLine.Id);
            var returnable = saleLine.Quantity - alreadyGone;
            if (request.Quantity > returnable)
            {
                return Result<List<SalesReturnLine>>.Fail("return.quantity", returnable == 0
                    ? "One of the items has already been returned in full."
                    : $"Only {returnable} of one item can still be returned.");
            }

            // The last units of a line refund exactly what is left of its total, so rounding never drifts.
            var refunded = earlier.Where(e => e.SaleLineId == saleLine.Id).Sum(e => e.RefundAmount);
            var refund = request.Quantity == returnable
                ? saleLine.LineTotal - refunded
                : PricingCalculator.Round(request.Quantity * saleLine.NetUnitPrice);
            lines.Add(new SalesReturnLine
            {
                SaleLineId = saleLine.Id,
                VariantId = saleLine.VariantId,
                Quantity = request.Quantity,
                Condition = request.Condition,
                RejectionReasonId = request.Condition == ReturnCondition.Damaged ? request.RejectionReasonId : null,
                RefundAmount = Math.Max(0m, refund),
                UnitCost = saleLine.UnitCost,
            });
        }

        return Result<List<SalesReturnLine>>.Success(lines);
    }

    /// <summary>Quantities waiting in pending returns for a sale, by sale line (optionally leaving one return out).</summary>
    private async Task<Dictionary<int, int>> PendingQuantitiesAsync(int saleId, int? exceptReturnId, CancellationToken cancellationToken)
    {
        var rows = await db.SalesReturnLines.AsNoTracking()
            .Where(l => l.SalesReturn!.SaleId == saleId && l.SalesReturn.Status == SalesReturnStatus.PendingApproval && l.SalesReturnId != exceptReturnId)
            .Select(l => new { l.SaleLineId, l.Quantity }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.GroupBy(r => r.SaleLineId).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity));
    }

    private async Task<Error?> RefundMethodErrorAsync(int? methodId, bool allowInternal, CancellationToken cancellationToken)
    {
        if (methodId is null)
        {
            return new Error("return.refund_method", "Choose how the money is paid back.");
        }

        return await db.PaymentMethods.AnyAsync(m => m.Id == methodId && m.IsActive && (allowInternal || !m.IsInternal), cancellationToken).ConfigureAwait(false)
            ? null
            : new Error("return.refund_method", "Choose an active payment method for the refund.");
    }

    private bool WithinWindow(DateOnly saleDate, int windowDays) => calendar.Today <= saleDate.AddDays(windowDays);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<SalesReturnCreated> Fail(string code, string message) => Result<SalesReturnCreated>.Fail(code, message);
}
