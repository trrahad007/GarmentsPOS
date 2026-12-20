using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Inventory;

/// <summary>
/// The rejections register (INV-04; docs/BUSINESS_WORKFLOWS.md §5). Rejected goods — refused at receiving or brought
/// back damaged — never count as stock. Each rejection is dealt with in parts: scrapped (written off, needs
/// <c>inventory.rejections.manage</c>), repaired and put back into stock (<c>inventory.rejections.restock</c>, managers:
/// a <c>RejectionRestock</c> movement at the variant's average cost), or returned to the supplier with a purchase
/// return (RET-02). Every part is an added <see cref="RejectionResolution"/>; the rejection keeps the resolved total.
/// </summary>
public sealed class RejectionService(
    IApplicationDbContext db,
    StockService stock,
    ICurrentUser currentUser,
    IClock clock,
    IBusinessCalendar calendar,
    IUserNames userNames)
{
    public async Task<PagedResult<RejectionRow>> ListAsync(RejectionQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rejections = db.Rejections.IgnoreQueryFilters().AsNoTracking();
        rejections = query.Status switch
        {
            RejectionFilter.Pending => rejections.Where(r => r.QuantityResolved < r.Quantity),
            RejectionFilter.Resolved => rejections.Where(r => r.QuantityResolved == r.Quantity),
            _ => rejections,
        };
        if (query.Source is { } source)
        {
            rejections = rejections.Where(r => r.SourceType == source);
        }

        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            rejections = rejections.Where(r => r.Variant!.Sku.Contains(search) || r.Variant.Product!.Name.Contains(search));
        }

        var page = await Project(rejections.OrderByDescending(r => r.RejectedAt).ThenByDescending(r => r.Id))
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);
        return new PagedResult<RejectionRow>(page.Items.Select(ToRow).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<RejectionDetails?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var raw = await Project(db.Rejections.IgnoreQueryFilters().AsNoTracking().Where(r => r.Id == id))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (raw is null)
        {
            return null;
        }

        var extra = await db.Rejections.IgnoreQueryFilters().AsNoTracking().Where(r => r.Id == id)
            .Select(r => new { r.Notes, r.Version, AverageCost = r.Variant!.AverageCost }).SingleAsync(cancellationToken).ConfigureAwait(false);
        var resolutions = await db.RejectionResolutions.AsNoTracking().Where(x => x.RejectionId == id).OrderBy(x => x.ResolvedAt).ThenBy(x => x.Id)
            .Select(x => new { x.Disposition, x.Quantity, x.UnitCost, x.Notes, x.ResolvedAt, x.ResolvedById })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var names = await userNames.GetAsync(resolutions.Select(x => x.ResolvedById).OfType<string>().Distinct().ToList(), cancellationToken).ConfigureAwait(false);
        var row = ToRow(raw);
        return new RejectionDetails(row, raw.SourceId, extra.Notes, extra.AverageCost, extra.Version,
            row.Outstanding > 0 && currentUser.HasPermission(Permissions.Inventory.RejectionsManage),
            row.Outstanding > 0 && currentUser.HasPermission(Permissions.Inventory.RejectionsRestock),
            resolutions.Select(x => new RejectionResolutionView(x.Disposition, x.Quantity, x.UnitCost, x.Notes, calendar.ToLocalTime(x.ResolvedAt),
                x.ResolvedById is null ? null : names.GetValueOrDefault(x.ResolvedById))).ToList());
    }

    /// <summary>Writes off part of a rejection (it is thrown away or sold off outside the shop's stock).</summary>
    public Task<Result> ScrapAsync(int id, Guid version, int quantity, string? notes, CancellationToken cancellationToken = default) =>
        ResolveAsync(id, version, quantity, notes, RejectionDisposition.Scrapped, cancellationToken);

    /// <summary>Puts repaired goods back into stock in the rejection's warehouse (managers only).</summary>
    public Task<Result> RestockAsync(int id, Guid version, int quantity, string? notes, CancellationToken cancellationToken = default) =>
        ResolveAsync(id, version, quantity, notes, RejectionDisposition.RepairedAndRestocked, cancellationToken);

    private async Task<Result> ResolveAsync(int id, Guid version, int quantity, string? notes, RejectionDisposition disposition, CancellationToken cancellationToken)
    {
        var permission = disposition == RejectionDisposition.RepairedAndRestocked ? Permissions.Inventory.RejectionsRestock : Permissions.Inventory.RejectionsManage;
        if (!currentUser.HasPermission(permission))
        {
            return Result.Fail(RejectionErrors.Forbidden, disposition == RejectionDisposition.RepairedAndRestocked
                ? "Only a manager can put repaired goods back into stock."
                : "You can't write off rejected goods.");
        }

        var cleanNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (cleanNotes is null || cleanNotes.Length > RejectionResolution.NotesLength)
        {
            return Result.Fail("rejection.notes", cleanNotes is null
                ? (disposition == RejectionDisposition.Scrapped ? "Say what happened to the goods, for example \"Torn beyond repair, thrown away\"." : "Say what was repaired.")
                : $"Use {RejectionResolution.NotesLength} characters or fewer.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var rejection = await db.Rejections.SingleOrDefaultAsync(r => r.Id == id, cancellationToken).ConfigureAwait(false);
        if (rejection is null)
        {
            return Result.Fail(RejectionErrors.NotFound, "That rejection doesn't exist.");
        }

        if (rejection.Version != version)
        {
            return Result.Fail("rejection.changed", "Someone else dealt with this rejection while you were looking at it. Check it and try again.");
        }

        if (quantity <= 0 || quantity > rejection.Outstanding)
        {
            return Result.Fail("rejection.quantity", rejection.Outstanding == 0
                ? "This rejection has already been dealt with in full."
                : $"Enter between 1 and {rejection.Outstanding}.");
        }

        var variant = await db.ProductVariants.IgnoreQueryFilters().SingleAsync(v => v.Id == rejection.VariantId, cancellationToken).ConfigureAwait(false);
        var resolution = new RejectionResolution
        {
            Disposition = disposition,
            Quantity = quantity,
            UnitCost = variant.AverageCost,
            Notes = cleanNotes,
            ResolvedAt = clock.UtcNow,
            ResolvedById = currentUser.UserId,
        };
        rejection.Resolutions.Add(resolution);
        rejection.QuantityResolved += quantity;
        if (rejection.Outstanding == 0)
        {
            // One outcome for the whole rejection only when every part went the same way; mixed outcomes stay as recorded
            // in the resolutions (the row keeps Pending, and the register shows "Dealt with").
            var earlier = await db.RejectionResolutions.Where(x => x.RejectionId == rejection.Id).Select(x => x.Disposition).Distinct()
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            rejection.Disposition = earlier.All(d => d == disposition) ? disposition : RejectionDisposition.Pending;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (disposition == RejectionDisposition.RepairedAndRestocked)
        {
            // At the current average cost, so putting them back doesn't move the average.
            var moved = await stock.IncreaseAsync(new StockMovement(rejection.VariantId, rejection.WarehouseId, quantity, StockTransactionType.RejectionRestock,
                StockSourceType.Rejection, rejection.Id, resolution.Id, variant.AverageCost, cleanNotes), cancellationToken).ConfigureAwait(false);
            if (moved.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return Result.Fail(moved.Errors[0]);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    private IQueryable<RawRow> Project(IQueryable<Rejection> rejections) =>
        rejections.Select(r => new RawRow
        {
            Id = r.Id,
            RejectedAt = r.RejectedAt,
            ProductName = r.Variant!.Product!.Name,
            Sku = r.Variant.Sku,
            ColorName = r.Variant.Color!.Name,
            SizeName = r.Variant.Size!.Name,
            WarehouseName = r.Warehouse!.Name,
            Source = r.SourceType,
            SourceId = r.SourceId,
            SourceNumber = r.SourceType == RejectionSource.GoodsReceipt
                ? db.GoodsReceipts.Where(g => g.Id == r.SourceId).Select(g => g.GrnNumber).FirstOrDefault()
                : r.SourceType == RejectionSource.SalesReturn
                    ? db.SalesReturns.Where(s => s.Id == r.SourceId).Select(s => s.ReturnNumber).FirstOrDefault()
                    : db.StockAdjustments.Where(a => a.Id == r.SourceId).Select(a => a.AdjustmentNumber).FirstOrDefault(),
            SupplierName = r.SourceType == RejectionSource.GoodsReceipt
                ? db.GoodsReceipts.IgnoreQueryFilters().Where(g => g.Id == r.SourceId).Select(g => g.Supplier!.SupplierName).FirstOrDefault()
                : null,
            Reason = r.RejectionReason!.Name,
            Quantity = r.Quantity,
            QuantityResolved = r.QuantityResolved,
            Disposition = r.Disposition,
        });

    private RejectionRow ToRow(RawRow r) => new(r.Id, calendar.ToLocalTime(r.RejectedAt), r.ProductName, r.Sku, r.ColorName, r.SizeName,
        r.WarehouseName, r.Source, r.SourceNumber, r.SupplierName, r.Reason, r.Quantity, r.QuantityResolved, r.Disposition);

    private sealed class RawRow
    {
        public int Id { get; init; }

        public DateTime RejectedAt { get; init; }

        public string ProductName { get; init; } = "";

        public string Sku { get; init; } = "";

        public string ColorName { get; init; } = "";

        public string SizeName { get; init; } = "";

        public string WarehouseName { get; init; } = "";

        public RejectionSource Source { get; init; }

        public int SourceId { get; init; }

        public string? SourceNumber { get; init; }

        public string? SupplierName { get; init; }

        public string Reason { get; init; } = "";

        public int Quantity { get; init; }

        public int QuantityResolved { get; init; }

        public RejectionDisposition Disposition { get; init; }
    }
}
