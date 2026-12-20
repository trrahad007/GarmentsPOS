using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Notifications;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Inventory;

/// <summary>
/// Stock adjustments (INV-05; docs/BUSINESS_WORKFLOWS.md §5). Inventory officers and managers request a correction
/// (<c>inventory.adjust.request</c>) with a reason; someone else holding <c>inventory.adjust.approve</c> decides. Approval
/// posts every line in one transaction, by variant: <c>AdjustmentIn</c>/<c>AdjustmentOut</c> at the current average cost,
/// refused cleanly if stock has gone below what is being taken out. Damaged goods taken out can be held in the
/// rejections register (then repaired back or written off there) instead of disappearing.
/// </summary>
public sealed class StockAdjustmentService(
    IApplicationDbContext db,
    IDocumentNumberGenerator numbers,
    StockService stock,
    NotificationService notifications,
    ICurrentUser currentUser,
    IClock clock,
    IBusinessCalendar calendar,
    IUserNames userNames)
{
    public const int MaxLines = 50;

    private bool CanRequest => currentUser.HasPermission(Permissions.Inventory.AdjustRequest);

    private bool CanApprove => currentUser.HasPermission(Permissions.Inventory.AdjustApprove);

    public async Task<StockAdjustmentForm?> GetFormAsync(CancellationToken cancellationToken = default)
    {
        if (!CanRequest)
        {
            return null;
        }

        var warehouses = await db.Warehouses.AsNoTracking().Where(w => w.IsActive).OrderByDescending(w => w.IsDefault).ThenBy(w => w.Name)
            .Select(w => new { w.Id, w.Name, w.IsDefault }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var reasons = await db.RejectionReasons.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new AdjustmentOption(r.Id, r.Name)).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new StockAdjustmentForm(warehouses.Select(w => new AdjustmentOption(w.Id, w.Name)).ToList(), reasons,
            warehouses.FirstOrDefault(w => w.IsDefault)?.Id ?? warehouses.FirstOrDefault()?.Id ?? 0);
    }

    public async Task<Result<int>> CreateAsync(StockAdjustmentRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!CanRequest)
        {
            return Result<int>.Fail(StockAdjustmentErrors.Forbidden, "You can't request stock adjustments.");
        }

        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        if (notes is null || notes.Length > StockAdjustment.NotesLength)
        {
            return Result<int>.Fail("adjustment.notes", notes is null
                ? "Say what happened, for example \"Found torn in the back room during the count\"."
                : $"Use {StockAdjustment.NotesLength} characters or fewer.");
        }

        if (!Enum.IsDefined(request.Reason))
        {
            return Result<int>.Fail("adjustment.reason", "Choose a reason.");
        }

        var lines = request.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Code) || l.QuantityChange != 0)
            .Select(l => (Code: l.Code?.Trim() ?? string.Empty, l.QuantityChange)).ToList();
        if (lines.Count == 0 || lines.Count > MaxLines || lines.Any(l => l.Code.Length == 0 || l.QuantityChange == 0))
        {
            return Result<int>.Fail("adjustment.lines", lines.Count > MaxLines
                ? $"Use {MaxLines} items or fewer per adjustment."
                : "Give each item a SKU or barcode and a change other than 0 (for example -2 or 3).");
        }

        if (request.Reason is StockAdjustmentReason.Found && lines.Any(l => l.QuantityChange < 0)
            || request.Reason is StockAdjustmentReason.Damage or StockAdjustmentReason.LossOrTheft && lines.Any(l => l.QuantityChange > 0))
        {
            return Result<int>.Fail("adjustment.direction", request.Reason == StockAdjustmentReason.Found
                ? "Found goods can only be added to stock."
                : "Damaged, lost or stolen goods can only be taken out of stock.");
        }

        if (!await db.Warehouses.AnyAsync(w => w.Id == request.WarehouseId && w.IsActive, cancellationToken).ConfigureAwait(false))
        {
            return Result<int>.Fail("adjustment.warehouse", "Choose a warehouse.");
        }

        if (request.RejectionReasonId is { } rejectionReason
            && (request.Reason != StockAdjustmentReason.Damage
                || !await db.RejectionReasons.AnyAsync(r => r.Id == rejectionReason && r.IsActive, cancellationToken).ConfigureAwait(false)))
        {
            return Result<int>.Fail("adjustment.rejection_reason", "Only damaged goods can be held in the rejections register, with one of its reasons.");
        }

        // Codes are SKUs or barcodes of current (not removed) variants.
        // SKUs are stored in capitals; text comparison is case-sensitive on some databases, so look up both spellings.
        var codes = lines.SelectMany(l => new[] { l.Code, l.Code.ToUpperInvariant() }).Distinct(StringComparer.Ordinal).ToList();
        var variants = await db.ProductVariants.AsNoTracking()
            .Where(v => codes.Contains(v.Sku) || (v.Barcode != null && codes.Contains(v.Barcode)))
            .Select(v => new { v.Id, v.Sku, v.Barcode }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var resolved = new List<(int VariantId, string Sku, int Change)>();
        foreach (var line in lines)
        {
            var variant = variants.FirstOrDefault(v => string.Equals(v.Sku, line.Code, StringComparison.OrdinalIgnoreCase)
                || string.Equals(v.Barcode, line.Code, StringComparison.OrdinalIgnoreCase));
            if (variant is null)
            {
                return Result<int>.Fail("adjustment.item", $"No item has the SKU or barcode \"{line.Code}\".");
            }

            resolved.Add((variant.Id, variant.Sku, line.QuantityChange));
        }

        if (resolved.GroupBy(l => l.VariantId).Any(g => g.Count() > 1))
        {
            return Result<int>.Fail("adjustment.lines", "An item is listed twice. Put its whole change on one line.");
        }

        foreach (var line in resolved.Where(l => l.Change < 0))
        {
            var onHand = await stock.GetOnHandAsync(line.VariantId, request.WarehouseId, cancellationToken).ConfigureAwait(false);
            if (-line.Change > onHand)
            {
                return Result<int>.Fail(StockAdjustmentErrors.Insufficient, $"Only {onHand} of {line.Sku} are in stock there, so no more than that can be taken out.");
            }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var adjustment = new StockAdjustment
        {
            AdjustmentNumber = await numbers.NextAsync(DocumentType.StockAdjustment, cancellationToken).ConfigureAwait(false),
            WarehouseId = request.WarehouseId,
            Reason = request.Reason,
            Notes = notes,
            RejectionReasonId = request.RejectionReasonId,
            Status = StockAdjustmentStatus.PendingApproval,
            RequestedAt = clock.UtcNow,
            RequestedById = currentUser.UserId,
        };
        foreach (var line in resolved)
        {
            adjustment.Lines.Add(new StockAdjustmentLine { VariantId = line.VariantId, QuantityChange = line.Change });
        }

        db.StockAdjustments.Add(adjustment);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await notifications.QueueForRoleAsync(Roles.Manager, new NotificationMessage(
            $"Stock adjustment {adjustment.AdjustmentNumber} needs approval",
            $"{resolved.Count} item(s): {notes}",
            $"/Inventory/Adjustments/{adjustment.Id}"), cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(adjustment.Id);
    }

    /// <summary>Approves and posts the adjustment: every line moves stock at the current average cost, in one transaction.</summary>
    public async Task<Result> ApproveAsync(int id, Guid version, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var loaded = await LoadPendingAsync(id, version, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Fail(loaded.Errors[0]);
        }

        var adjustment = loaded.Value;
        var ids = adjustment.Lines.Select(l => l.VariantId).ToList();
        var costs = await db.ProductVariants.IgnoreQueryFilters().Where(v => ids.Contains(v.Id))
            .Select(v => new { v.Id, v.AverageCost, v.Sku }).ToDictionaryAsync(v => v.Id, cancellationToken).ConfigureAwait(false);
        adjustment.Status = StockAdjustmentStatus.Approved;
        adjustment.ApprovedAt = clock.UtcNow;
        adjustment.ApprovedById = currentUser.UserId;
        foreach (var line in adjustment.Lines)
        {
            line.UnitCost = costs[line.VariantId].AverageCost;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false); // claims the version: a second approver fails here

        foreach (var line in adjustment.Lines.OrderBy(l => l.VariantId))
        {
            var movement = new StockMovement(line.VariantId, adjustment.WarehouseId, Math.Abs(line.QuantityChange),
                line.QuantityChange > 0 ? StockTransactionType.AdjustmentIn : StockTransactionType.AdjustmentOut,
                StockSourceType.StockAdjustment, adjustment.Id, line.Id, line.UnitCost, adjustment.AdjustmentNumber);
            var moved = line.QuantityChange > 0
                ? await stock.IncreaseAsync(movement, cancellationToken).ConfigureAwait(false)
                : await stock.DecreaseAsync(movement, cancellationToken).ConfigureAwait(false);
            if (moved.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return moved.Errors[0].Code == StockErrors.Insufficient
                    ? Result.Fail(StockAdjustmentErrors.Insufficient, $"There is no longer enough {costs[line.VariantId].Sku} in stock to take out {-line.QuantityChange}. Reject this adjustment and request a new one.")
                    : Result.Fail(moved.Errors[0]);
            }

            if (line.QuantityChange < 0 && adjustment.RejectionReasonId is { } reason)
            {
                db.Rejections.Add(new Rejection
                {
                    VariantId = line.VariantId, WarehouseId = adjustment.WarehouseId, SourceType = RejectionSource.StockAdjustment,
                    SourceId = adjustment.Id, SourceLineId = line.Id, Quantity = -line.QuantityChange, RejectionReasonId = reason,
                    Notes = adjustment.Notes, RejectedAt = clock.UtcNow,
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public async Task<Result> RejectAsync(int id, Guid version, string? note, CancellationToken cancellationToken = default)
    {
        var clean = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (clean is null || clean.Length > StockAdjustment.NotesLength)
        {
            return Result.Fail("adjustment.reject_note", clean is null ? "Say why the adjustment is turned down." : $"Use {StockAdjustment.NotesLength} characters or fewer.");
        }

        var loaded = await LoadPendingAsync(id, version, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Fail(loaded.Errors[0]);
        }

        var adjustment = loaded.Value;
        adjustment.Status = StockAdjustmentStatus.Rejected;
        adjustment.RejectedAt = clock.UtcNow;
        adjustment.RejectedById = currentUser.UserId;
        adjustment.RejectionNote = clean;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public async Task<PagedResult<StockAdjustmentRow>> ListAsync(StockAdjustmentQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var adjustments = db.StockAdjustments.AsNoTracking();
        if (!CanRequest && !CanApprove)
        {
            adjustments = adjustments.Where(a => false);
        }

        if (query.Status is { } status)
        {
            adjustments = adjustments.Where(a => a.Status == status);
        }

        var page = await adjustments.OrderByDescending(a => a.RequestedAt).ThenByDescending(a => a.Id)
            .Select(a => new
            {
                a.Id, a.AdjustmentNumber, a.RequestedAt, Warehouse = a.Warehouse!.Name, a.Reason, a.Status,
                UnitsIn = a.Lines.Where(l => l.QuantityChange > 0).Sum(l => (int?)l.QuantityChange) ?? 0,
                UnitsOut = a.Lines.Where(l => l.QuantityChange < 0).Sum(l => (int?)-l.QuantityChange) ?? 0,
            })
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);
        return new PagedResult<StockAdjustmentRow>(
            page.Items.Select(a => new StockAdjustmentRow(a.Id, a.AdjustmentNumber, calendar.ToLocalTime(a.RequestedAt), a.Warehouse, a.Reason, a.UnitsIn, a.UnitsOut, a.Status)).ToList(),
            page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<StockAdjustmentDetails?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        if (!CanRequest && !CanApprove)
        {
            return null;
        }

        var a = await db.StockAdjustments.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id, x.AdjustmentNumber, x.RequestedAt, x.WarehouseId, Warehouse = x.Warehouse!.Name, x.Reason, x.Notes,
                RejectionReason = x.RejectionReason == null ? null : x.RejectionReason.Name, x.Status, x.RequestedById, x.ApprovedById,
                x.ApprovedAt, x.RejectedById, x.RejectionNote, x.Version,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (a is null)
        {
            return null;
        }

        var lines = await db.StockAdjustmentLines.AsNoTracking().IgnoreQueryFilters().Where(l => l.StockAdjustmentId == id).OrderBy(l => l.Id)
            .Select(l => new
            {
                l.VariantId, l.Variant!.Sku, ProductName = l.Variant.Product!.Name, ColorName = l.Variant.Color!.Name, SizeName = l.Variant.Size!.Name,
                l.QuantityChange, l.UnitCost,
                OnHand = db.StockBalances.Where(b => b.VariantId == l.VariantId && b.WarehouseId == a.WarehouseId).Select(b => (int?)b.QuantityOnHand).FirstOrDefault() ?? 0,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var names = await userNames.GetAsync(new[] { a.RequestedById, a.ApprovedById, a.RejectedById }.OfType<string>().Distinct().ToList(), cancellationToken).ConfigureAwait(false);
        string? Name(string? userId) => userId is null ? null : names.GetValueOrDefault(userId);
        var own = a.RequestedById is not null && a.RequestedById == currentUser.UserId;
        return new StockAdjustmentDetails(a.Id, a.AdjustmentNumber, calendar.ToLocalTime(a.RequestedAt), a.WarehouseId, a.Warehouse, a.Reason, a.Notes,
            a.RejectionReason, a.Status, Name(a.RequestedById), Name(a.ApprovedById), a.ApprovedAt is { } at ? calendar.ToLocalTime(at) : null,
            Name(a.RejectedById), a.RejectionNote, a.Version, CanApprove && !own && a.Status == StockAdjustmentStatus.PendingApproval, own,
            lines.Select(l => new StockAdjustmentLineView(l.VariantId, l.Sku, l.ProductName, l.ColorName, l.SizeName, l.QuantityChange, l.UnitCost, l.OnHand)).ToList());
    }

    private async Task<Result<StockAdjustment>> LoadPendingAsync(int id, Guid version, CancellationToken cancellationToken)
    {
        if (!CanApprove)
        {
            return Result<StockAdjustment>.Fail(StockAdjustmentErrors.Forbidden, "Only a manager can approve or reject stock adjustments.");
        }

        var adjustment = await db.StockAdjustments.Include(a => a.Lines).SingleOrDefaultAsync(a => a.Id == id, cancellationToken).ConfigureAwait(false);
        if (adjustment is null)
        {
            return Result<StockAdjustment>.Fail(StockAdjustmentErrors.NotFound, "That stock adjustment doesn't exist.");
        }

        if (adjustment.Status != StockAdjustmentStatus.PendingApproval)
        {
            return Result<StockAdjustment>.Fail("adjustment.decided", $"{adjustment.AdjustmentNumber} has already been decided.");
        }

        if (adjustment.RequestedById is not null && adjustment.RequestedById == currentUser.UserId)
        {
            return Result<StockAdjustment>.Fail(StockAdjustmentErrors.SelfApproval, "You asked for this adjustment, so someone else has to decide it.");
        }

        return adjustment.Version != version
            ? Result<StockAdjustment>.Fail("adjustment.changed", $"{adjustment.AdjustmentNumber} changed while you were looking at it. Check it and try again.")
            : Result<StockAdjustment>.Success(adjustment);
    }
}
