using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.Notifications;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Purchasing;

/// <summary>
/// Purchase returns (RET-02; docs/BUSINESS_WORKFLOWS.md §4). Requested from one goods receipt by holders of
/// <c>purchasing.returns.create</c>, decided by <c>purchasing.returns.approve</c> (the requester can't approve their own
/// when <c>Purchasing.BlockSelfApproval</c> is on, as for purchase orders). Approving posts in one transaction:
/// goods from stock go out with <c>PurchaseReturn</c> movements (refused cleanly if they were sold meanwhile) and credit
/// the supplier (<see cref="GoodsReceipt.ReturnedAmount"/>, lowering what is owed); rejected goods are resolved as
/// returned to the supplier (no stock change, no credit: they were never paid for). Then it can be marked dispatched.
/// </summary>
public sealed class PurchaseReturnService(
    IApplicationDbContext db,
    IDocumentNumberGenerator numbers,
    StockService stock,
    NotificationService notifications,
    AppSettings settings,
    ICurrentUser currentUser,
    IClock clock,
    IBusinessCalendar calendar,
    IUserNames userNames)
{
    /// <summary>What can still go back from a receipt; null without <c>purchasing.returns.create</c> or when the receipt doesn't exist.</summary>
    public async Task<ReturnableReceipt?> GetReturnableAsync(int goodsReceiptId, CancellationToken cancellationToken = default)
    {
        if (!currentUser.HasPermission(Permissions.Purchasing.ReturnsCreate))
        {
            return null;
        }

        var receipt = await db.GoodsReceipts.IgnoreQueryFilters().AsNoTracking().Where(g => g.Id == goodsReceiptId)
            .Select(g => new { g.Id, g.GrnNumber, Supplier = g.Supplier!.SupplierName, g.SupplierInvoiceNumber, g.ReceivedAt })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (receipt is null)
        {
            return null;
        }

        return new ReturnableReceipt(receipt.Id, receipt.GrnNumber, receipt.Supplier, receipt.SupplierInvoiceNumber,
            calendar.ToLocalTime(receipt.ReceivedAt), await ReturnableLinesAsync(goodsReceiptId, null, cancellationToken).ConfigureAwait(false));
    }

    public async Task<Result<int>> CreateAsync(PurchaseReturnRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!currentUser.HasPermission(Permissions.Purchasing.ReturnsCreate))
        {
            return Result<int>.Fail(PurchaseReturnErrors.Forbidden, "You can't return goods to suppliers.");
        }

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is null || reason.Length > PurchaseReturn.ReasonLength)
        {
            return Result<int>.Fail("purchasereturn.reason", reason is null
                ? "Say why the goods are going back, for example \"Colour runs after washing\"."
                : $"Use {PurchaseReturn.ReasonLength} characters or fewer for the reason.");
        }

        var wanted = request.Lines.Where(l => l.Quantity != 0).ToList();
        if (wanted.Count == 0 || wanted.Any(l => l.Quantity < 0)
            || wanted.GroupBy(l => (l.GoodsReceiptLineId, l.RejectionId)).Any(g => g.Count() > 1))
        {
            return Result<int>.Fail("purchasereturn.lines", "Choose at least one item, each once, with a quantity above 0.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var receipt = await db.GoodsReceipts.SingleOrDefaultAsync(g => g.Id == request.GoodsReceiptId, cancellationToken).ConfigureAwait(false);
        if (receipt is null)
        {
            return Result<int>.Fail(PurchaseReturnErrors.NotFound, "That goods receipt doesn't exist.");
        }

        var returnable = await ReturnableLinesAsync(receipt.Id, null, cancellationToken).ConfigureAwait(false);
        var record = new PurchaseReturn
        {
            ReturnNumber = await numbers.NextAsync(DocumentType.PurchaseReturn, cancellationToken).ConfigureAwait(false),
            GoodsReceiptId = receipt.Id,
            SupplierId = receipt.SupplierId,
            WarehouseId = receipt.WarehouseId,
            Reason = reason,
            RequestedAt = clock.UtcNow,
            RequestedById = currentUser.UserId,
        };
        var requestedLineIds = request.Lines.Select(l => l.GoodsReceiptLineId).Distinct().ToList();
        var variants = await db.GoodsReceiptLines.Where(l => requestedLineIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.VariantId, cancellationToken).ConfigureAwait(false); // one query, not one per line (QA-04)
        foreach (var line in wanted)
        {
            var available = returnable.SingleOrDefault(r => r.GoodsReceiptLineId == line.GoodsReceiptLineId && r.RejectionId == line.RejectionId);
            if (available is null || line.Quantity > available.Available)
            {
                return Result<int>.Fail("purchasereturn.quantity", available is null
                    ? "An item isn't on this receipt or has nothing left to return."
                    : $"Only {available.Available} of {available.Sku}{(available.FromStock ? "" : " (rejected)")} can go back.");
            }

            record.Lines.Add(new PurchaseReturnLine
            {
                GoodsReceiptLineId = line.GoodsReceiptLineId,
                VariantId = variants[line.GoodsReceiptLineId],
                Quantity = line.Quantity,
                UnitCost = available.UnitCost,
                RejectionId = line.RejectionId,
            });
        }

        record.CreditAmount = record.Lines.Where(l => l.FromStock).Sum(l => decimal.Round(l.Quantity * l.UnitCost, 2, MidpointRounding.AwayFromZero));
        // Claim the receipt's version: two requests racing for the same goods can't both pass the check above.
        receipt.Version = Guid.NewGuid();
        db.PurchaseReturns.Add(record);
        await notifications.QueueForRoleAsync(Roles.Manager, new NotificationMessage(
            $"Purchase return {record.ReturnNumber} needs approval",
            $"{record.Lines.Sum(l => l.Quantity)} item(s) from {receipt.GrnNumber} going back: {reason}",
            null, NotificationSeverity.Info), cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(record.Id);
    }

    /// <summary>Approves and posts the return: stock out and supplier credit for goods from stock, rejections resolved.</summary>
    public async Task<Result> ApproveAsync(int id, Guid version, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var loaded = await LoadPendingAsync(id, version, approving: true, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Fail(loaded.Errors[0]);
        }

        var record = loaded.Value;
        var receipt = await db.GoodsReceipts.SingleAsync(g => g.Id == record.GoodsReceiptId, cancellationToken).ConfigureAwait(false);
        var stillReturnable = await ReturnableLinesAsync(receipt.Id, record.Id, cancellationToken).ConfigureAwait(false);
        foreach (var line in record.Lines)
        {
            var available = stillReturnable.SingleOrDefault(r => r.GoodsReceiptLineId == line.GoodsReceiptLineId && r.RejectionId == line.RejectionId);
            if (available is null || line.Quantity > available.Available)
            {
                return Result.Fail("purchasereturn.quantity", "Some of these goods have already gone back on another return. Reject this one and make a new one.");
            }
        }

        record.Status = PurchaseReturnStatus.Approved;
        record.ApprovedAt = clock.UtcNow;
        record.ApprovedById = currentUser.UserId;
        receipt.ReturnedAmount += record.CreditAmount;
        // Everything the rejected lines need, in three queries rather than three per line (QA-04).
        var rejectionIds = record.Lines.Where(l => !l.FromStock).Select(l => l.RejectionId!.Value).Distinct().ToList();
        var rejections = await db.Rejections.Where(r => rejectionIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, cancellationToken).ConfigureAwait(false);
        var rejectedVariantIds = rejections.Values.Select(r => r.VariantId).Distinct().ToList();
        var averageCosts = await db.ProductVariants.IgnoreQueryFilters().Where(v => rejectedVariantIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.AverageCost, cancellationToken).ConfigureAwait(false);
        var earlierDispositions = (await db.RejectionResolutions.Where(x => rejectionIds.Contains(x.RejectionId)).Select(x => new { x.RejectionId, x.Disposition })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .GroupBy(x => x.RejectionId).ToDictionary(g => g.Key, g => g.Select(x => x.Disposition).Distinct().ToList());
        foreach (var line in record.Lines.Where(l => !l.FromStock))
        {
            var rejection = rejections[line.RejectionId!.Value];
            var averageCost = averageCosts[rejection.VariantId];
            rejection.Resolutions.Add(new RejectionResolution
            {
                Disposition = RejectionDisposition.ReturnToSupplier,
                Quantity = line.Quantity,
                UnitCost = averageCost,
                Notes = $"{record.ReturnNumber}: {record.Reason}",
                ResolvedAt = clock.UtcNow,
                ResolvedById = currentUser.UserId,
            });
            var earlier = earlierDispositions.GetValueOrDefault(rejection.Id) ?? [];
            rejection.QuantityResolved += line.Quantity;
            if (rejection.Outstanding == 0)
            {
                rejection.Disposition = earlier.All(d => d == RejectionDisposition.ReturnToSupplier) ? RejectionDisposition.ReturnToSupplier : RejectionDisposition.Pending;
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        foreach (var line in record.Lines.Where(l => l.FromStock).OrderBy(l => l.VariantId).ThenBy(l => l.Id))
        {
            var moved = await stock.DecreaseAsync(new StockMovement(line.VariantId, record.WarehouseId, line.Quantity, StockTransactionType.PurchaseReturn,
                StockSourceType.PurchaseReturn, record.Id, line.Id, line.UnitCost, record.ReturnNumber), cancellationToken).ConfigureAwait(false);
            if (moved.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return moved.Errors[0].Code == StockErrors.Insufficient
                    ? Result.Fail("purchasereturn.stock", "Some of these goods are no longer in stock (sold or moved since). Reject this return and make a new one for what is left.")
                    : Result.Fail(moved.Errors[0]);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public async Task<Result> RejectAsync(int id, Guid version, string? reason, CancellationToken cancellationToken = default)
    {
        var cleanReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (cleanReason is null || cleanReason.Length > PurchaseReturn.ReasonLength)
        {
            return Result.Fail("purchasereturn.reject_reason", cleanReason is null ? "Say why the return is turned down." : $"Use {PurchaseReturn.ReasonLength} characters or fewer.");
        }

        var loaded = await LoadPendingAsync(id, version, approving: false, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Fail(loaded.Errors[0]);
        }

        var record = loaded.Value;
        record.Status = PurchaseReturnStatus.Rejected;
        record.RejectedAt = clock.UtcNow;
        record.RejectedById = currentUser.UserId;
        record.RejectionReason = cleanReason;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>Records that an approved return has been handed to the supplier.</summary>
    public async Task<Result> DispatchAsync(int id, Guid version, string? reference, CancellationToken cancellationToken = default)
    {
        if (!currentUser.HasPermission(Permissions.Purchasing.ReturnsCreate))
        {
            return Result.Fail(PurchaseReturnErrors.Forbidden, "You can't dispatch purchase returns.");
        }

        var cleanReference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        if (cleanReference is null || cleanReference.Length > PurchaseReturn.ReferenceLength)
        {
            return Result.Fail("purchasereturn.reference", cleanReference is null
                ? "Enter the courier, challan or gate-pass reference."
                : $"Use {PurchaseReturn.ReferenceLength} characters or fewer.");
        }

        var record = await db.PurchaseReturns.SingleOrDefaultAsync(r => r.Id == id, cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            return Result.Fail(PurchaseReturnErrors.NotFound, "That purchase return doesn't exist.");
        }

        if (record.Status != PurchaseReturnStatus.Approved)
        {
            return Result.Fail("purchasereturn.status", "Only an approved return that hasn't been dispatched can be marked dispatched.");
        }

        if (record.Version != version)
        {
            return Result.Fail("purchasereturn.changed", $"{record.ReturnNumber} changed while you were looking at it. Check it and try again.");
        }

        record.Status = PurchaseReturnStatus.Dispatched;
        record.DispatchedAt = clock.UtcNow;
        record.DispatchedById = currentUser.UserId;
        record.DispatchReference = cleanReference;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public async Task<PagedResult<PurchaseReturnRow>> ListAsync(PurchaseReturnQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var returns = db.PurchaseReturns.IgnoreQueryFilters().AsNoTracking();
        if (query.Status is { } status)
        {
            returns = returns.Where(r => r.Status == status);
        }

        var page = await returns.OrderByDescending(r => r.RequestedAt).ThenByDescending(r => r.Id)
            .Select(r => new
            {
                r.Id, r.ReturnNumber, r.RequestedAt, r.GoodsReceipt!.GrnNumber, Supplier = r.Supplier!.SupplierName,
                Quantity = r.Lines.Sum(l => l.Quantity), r.CreditAmount, r.Status,
            })
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);
        return new PagedResult<PurchaseReturnRow>(
            page.Items.Select(r => new PurchaseReturnRow(r.Id, r.ReturnNumber, calendar.ToLocalTime(r.RequestedAt), r.GrnNumber, r.Supplier,
                r.Quantity, r.CreditAmount, r.Status)).ToList(),
            page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<PurchaseReturnDetails?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var r = await db.PurchaseReturns.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id, x.ReturnNumber, x.RequestedAt, x.GoodsReceiptId, x.GoodsReceipt!.GrnNumber, x.SupplierId, Supplier = x.Supplier!.SupplierName,
                x.Reason, x.Status, x.CreditAmount, x.RequestedById, x.ApprovedById, x.ApprovedAt, x.RejectedById, x.RejectionReason,
                x.DispatchedAt, x.DispatchReference, x.Version,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (r is null)
        {
            return null;
        }

        var lines = await db.PurchaseReturnLines.IgnoreQueryFilters().AsNoTracking().Where(l => l.PurchaseReturnId == id).OrderBy(l => l.Id)
            .Select(l => new PurchaseReturnLineView(l.GoodsReceiptLine!.Variant!.Product!.Name, l.GoodsReceiptLine.Variant.Sku,
                l.GoodsReceiptLine.Variant.Color!.Name, l.GoodsReceiptLine.Variant.Size!.Name, l.Quantity, l.UnitCost, l.RejectionId == null))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var names = await userNames.GetAsync(new[] { r.RequestedById, r.ApprovedById, r.RejectedById }.OfType<string>().Distinct().ToList(), cancellationToken).ConfigureAwait(false);
        string? Name(string? userId) => userId is null ? null : names.GetValueOrDefault(userId);
        var pending = r.Status == PurchaseReturnStatus.PendingApproval;
        var canDecide = pending && currentUser.HasPermission(Permissions.Purchasing.ReturnsApprove)
            && (r.RequestedById != currentUser.UserId || !await BlocksSelfApprovalAsync(cancellationToken).ConfigureAwait(false));
        return new PurchaseReturnDetails(r.Id, r.ReturnNumber, calendar.ToLocalTime(r.RequestedAt), r.GoodsReceiptId, r.GrnNumber, r.SupplierId, r.Supplier,
            r.Reason, r.Status, r.CreditAmount, Name(r.RequestedById), Name(r.ApprovedById), r.ApprovedAt is { } a ? calendar.ToLocalTime(a) : null,
            Name(r.RejectedById), r.RejectionReason, r.DispatchedAt is { } d ? calendar.ToLocalTime(d) : null, r.DispatchReference, r.Version,
            canDecide, r.Status == PurchaseReturnStatus.Approved && currentUser.HasPermission(Permissions.Purchasing.ReturnsCreate), lines);
    }

    /// <summary>Returns raised from one receipt (shown on the receipt).</summary>
    public async Task<IReadOnlyList<PurchaseReturnRow>> ForReceiptAsync(int goodsReceiptId, CancellationToken cancellationToken = default)
    {
        var rows = await db.PurchaseReturns.AsNoTracking().Where(r => r.GoodsReceiptId == goodsReceiptId).OrderBy(r => r.RequestedAt)
            .Select(r => new { r.Id, r.ReturnNumber, r.RequestedAt, r.GoodsReceipt!.GrnNumber, Supplier = r.Supplier!.SupplierName, Quantity = r.Lines.Sum(l => l.Quantity), r.CreditAmount, r.Status })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(r => new PurchaseReturnRow(r.Id, r.ReturnNumber, calendar.ToLocalTime(r.RequestedAt), r.GrnNumber, r.Supplier, r.Quantity, r.CreditAmount, r.Status)).ToList();
    }

    private Task<bool> BlocksSelfApprovalAsync(CancellationToken cancellationToken) =>
        settings.GetBoolAsync(AppSettings.BlockPurchaseOrderSelfApproval, defaultValue: false, cancellationToken);

    private async Task<Result<PurchaseReturn>> LoadPendingAsync(int id, Guid version, bool approving, CancellationToken cancellationToken)
    {
        if (!currentUser.HasPermission(Permissions.Purchasing.ReturnsApprove))
        {
            return Result<PurchaseReturn>.Fail(PurchaseReturnErrors.Forbidden, "Only a manager can approve or reject a purchase return.");
        }

        var record = await db.PurchaseReturns.Include(r => r.Lines).SingleOrDefaultAsync(r => r.Id == id, cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            return Result<PurchaseReturn>.Fail(PurchaseReturnErrors.NotFound, "That purchase return doesn't exist.");
        }

        if (record.Status != PurchaseReturnStatus.PendingApproval)
        {
            return Result<PurchaseReturn>.Fail("purchasereturn.decided", $"{record.ReturnNumber} has already been decided.");
        }

        if (approving && record.RequestedById == currentUser.UserId && await BlocksSelfApprovalAsync(cancellationToken).ConfigureAwait(false))
        {
            return Result<PurchaseReturn>.Fail(PurchaseReturnErrors.SelfApproval, "You asked for this return, so another manager has to approve it.");
        }

        return record.Version != version
            ? Result<PurchaseReturn>.Fail("purchasereturn.changed", $"{record.ReturnNumber} changed while you were looking at it. Check it and try again.")
            : Result<PurchaseReturn>.Success(record);
    }

    /// <summary>
    /// For each receipt line: accepted goods not yet sent back (approved, dispatched or pending returns count), and each of
    /// its rejections with what is still waiting (less pending returns). Optionally leaves one return out.
    /// </summary>
    private async Task<List<ReturnableReceiptLine>> ReturnableLinesAsync(int goodsReceiptId, int? exceptReturnId, CancellationToken cancellationToken)
    {
        var lines = await db.GoodsReceiptLines.IgnoreQueryFilters().AsNoTracking().Where(l => l.GoodsReceiptId == goodsReceiptId).OrderBy(l => l.Id)
            .Select(l => new
            {
                l.Id, l.Variant!.Product!.Name, l.Variant.Sku, Color = l.Variant.Color!.Name, Size = l.Variant.Size!.Name, l.UnitCost, l.QuantityAccepted,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var taken = await db.PurchaseReturnLines.AsNoTracking()
            .Where(l => l.PurchaseReturn!.GoodsReceiptId == goodsReceiptId && l.PurchaseReturn.Status != PurchaseReturnStatus.Rejected && l.PurchaseReturnId != exceptReturnId)
            .Select(l => new { l.GoodsReceiptLineId, l.RejectionId, l.Quantity, Pending = l.PurchaseReturn!.Status == PurchaseReturnStatus.PendingApproval })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var lineIds = lines.Select(l => l.Id).ToList();
        var rejections = await db.Rejections.AsNoTracking()
            .Where(r => r.SourceType == RejectionSource.GoodsReceipt && r.SourceId == goodsReceiptId && r.SourceLineId != null && lineIds.Contains(r.SourceLineId.Value))
            .Select(r => new { r.Id, LineId = r.SourceLineId!.Value, Waiting = r.Quantity - r.QuantityResolved, Reason = r.RejectionReason!.Name })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var result = new List<ReturnableReceiptLine>();
        foreach (var l in lines)
        {
            var fromStock = l.QuantityAccepted - taken.Where(t => t.GoodsReceiptLineId == l.Id && t.RejectionId == null).Sum(t => t.Quantity);
            if (fromStock > 0)
            {
                result.Add(new ReturnableReceiptLine(l.Id, null, l.Name, l.Sku, l.Color, l.Size, l.UnitCost, fromStock, null));
            }

            foreach (var r in rejections.Where(r => r.LineId == l.Id))
            {
                // Approved returns are already in the rejection's resolved count; only pending ones still need reserving.
                var waiting = r.Waiting - taken.Where(t => t.RejectionId == r.Id && t.Pending).Sum(t => t.Quantity);
                if (waiting > 0)
                {
                    result.Add(new ReturnableReceiptLine(l.Id, r.Id, l.Name, l.Sku, l.Color, l.Size, l.UnitCost, waiting, r.Reason));
                }
            }
        }

        return result;
    }
}
