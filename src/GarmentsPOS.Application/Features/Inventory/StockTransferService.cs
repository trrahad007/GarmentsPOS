using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Inventory;

/// <summary>
/// Stock transfers between warehouses (INV-06; docs/BUSINESS_WORKFLOWS.md §5). Holders of <c>inventory.transfer</c>
/// post a transfer on save: every line leaves the source and arrives at the destination in one transaction, or nothing
/// moves. Stock rows are touched in (variant, warehouse) order so transfers in opposite directions can't deadlock.
/// Average cost doesn't change; a mistake is undone with <see cref="ReverseAsync"/>, a transfer back.
/// </summary>
public sealed class StockTransferService(
    IApplicationDbContext db,
    IDocumentNumberGenerator numbers,
    StockService stock,
    ICurrentUser currentUser,
    IClock clock,
    IBusinessCalendar calendar,
    IUserNames userNames)
{
    public const int MaxLines = 50;

    private bool CanTransfer => currentUser.HasPermission(Permissions.Inventory.Transfer);

    public async Task<StockTransferForm?> GetFormAsync(CancellationToken cancellationToken = default)
    {
        if (!CanTransfer)
        {
            return null;
        }

        var warehouses = await db.Warehouses.AsNoTracking().Where(w => w.IsActive).OrderByDescending(w => w.IsDefault).ThenBy(w => w.Name)
            .Select(w => new AdjustmentOption(w.Id, w.Name)).ToListAsync(cancellationToken).ConfigureAwait(false);
        // Default: from the back room into the shop.
        var main = warehouses.FirstOrDefault()?.Id ?? 0;
        var other = warehouses.Skip(1).FirstOrDefault()?.Id ?? 0;
        return new StockTransferForm(warehouses, other, main);
    }

    public async Task<Result<int>> CreateAsync(StockTransferRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!CanTransfer)
        {
            return Result<int>.Fail(StockTransferErrors.Forbidden, "You can't move stock between warehouses.");
        }

        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        if (notes is { Length: > StockTransfer.NotesLength })
        {
            return Result<int>.Fail("transfer.notes", $"Use {StockTransfer.NotesLength} characters or fewer for the notes.");
        }

        if (request.FromWarehouseId == request.ToWarehouseId)
        {
            return Result<int>.Fail("transfer.warehouses", "Choose two different warehouses.");
        }

        var active = await db.Warehouses.AsNoTracking().Where(w => w.IsActive && (w.Id == request.FromWarehouseId || w.Id == request.ToWarehouseId))
            .CountAsync(cancellationToken).ConfigureAwait(false);
        if (active != 2)
        {
            return Result<int>.Fail("transfer.warehouses", "Choose the warehouses to move stock from and to.");
        }

        var lines = request.Lines.Where(l => !string.IsNullOrWhiteSpace(l.Code) || l.Quantity != 0)
            .Select(l => (Code: l.Code?.Trim() ?? string.Empty, l.Quantity)).ToList();
        if (lines.Count == 0 || lines.Count > MaxLines || lines.Any(l => l.Code.Length == 0 || l.Quantity <= 0))
        {
            return Result<int>.Fail("transfer.lines", lines.Count > MaxLines
                ? $"Use {MaxLines} items or fewer per transfer."
                : "Give each item a SKU or barcode and a quantity above 0.");
        }

        var found = await VariantCodes.ResolveAsync(db, lines.Select(l => l.Code).ToList(), cancellationToken).ConfigureAwait(false);
        if (found.IsFailure)
        {
            return Result<int>.Fail("transfer.item", found.Errors[0].Message);
        }

        var resolved = found.Value.Select((v, i) => (v.VariantId, v.Sku, lines[i].Quantity)).ToList();
        if (resolved.GroupBy(l => l.VariantId).Any(g => g.Count() > 1))
        {
            return Result<int>.Fail("transfer.lines", "An item is listed twice. Put its whole quantity on one line.");
        }

        return await PostAsync(request.FromWarehouseId, request.ToWarehouseId, resolved, notes, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Moves everything from a transfer back where it came from, once.</summary>
    public async Task<Result<int>> ReverseAsync(int id, CancellationToken cancellationToken = default)
    {
        if (!CanTransfer)
        {
            return Result<int>.Fail(StockTransferErrors.Forbidden, "You can't move stock between warehouses.");
        }

        var original = await db.StockTransfers.AsNoTracking().Include(t => t.Lines).ThenInclude(l => l.Variant)
            .IgnoreQueryFilters().SingleOrDefaultAsync(t => t.Id == id, cancellationToken).ConfigureAwait(false);
        if (original is null)
        {
            return Result<int>.Fail(StockTransferErrors.NotFound, "That transfer doesn't exist.");
        }

        if (original.ReversesTransferId is not null)
        {
            return Result<int>.Fail("transfer.reverse", $"{original.TransferNumber} already undoes another transfer. Make a new transfer instead.");
        }

        if (await db.StockTransfers.AnyAsync(t => t.ReversesTransferId == id, cancellationToken).ConfigureAwait(false))
        {
            return Result<int>.Fail("transfer.reverse", $"{original.TransferNumber} has already been moved back.");
        }

        return await PostAsync(original.ToWarehouseId, original.FromWarehouseId,
            original.Lines.Select(l => (l.VariantId, l.Variant!.Sku, l.Quantity)).ToList(),
            $"Moves {original.TransferNumber} back", original.Id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<PagedResult<StockTransferRow>> ListAsync(StockTransferQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var transfers = db.StockTransfers.AsNoTracking();
        if (!CanTransfer)
        {
            transfers = transfers.Where(t => false);
        }

        if (query.WarehouseId is { } warehouse)
        {
            transfers = transfers.Where(t => t.FromWarehouseId == warehouse || t.ToWarehouseId == warehouse);
        }

        var page = await transfers.OrderByDescending(t => t.CompletedAt).ThenByDescending(t => t.Id)
            .Select(t => new
            {
                t.Id, t.TransferNumber, t.CompletedAt, From = t.FromWarehouse!.Name, To = t.ToWarehouse!.Name,
                Units = t.Lines.Sum(l => l.Quantity), IsReversal = t.ReversesTransferId != null,
            })
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);
        return new PagedResult<StockTransferRow>(
            page.Items.Select(t => new StockTransferRow(t.Id, t.TransferNumber, calendar.ToLocalTime(t.CompletedAt), t.From, t.To, t.Units, t.IsReversal)).ToList(),
            page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<StockTransferDetails?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        if (!CanTransfer)
        {
            return null;
        }

        var t = await db.StockTransfers.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id, x.TransferNumber, x.CompletedAt, x.CompletedById, x.FromWarehouseId, From = x.FromWarehouse!.Name, x.ToWarehouseId,
                To = x.ToWarehouse!.Name, x.Notes, x.ReversesTransferId,
                ReversesNumber = db.StockTransfers.Where(o => o.Id == x.ReversesTransferId).Select(o => o.TransferNumber).FirstOrDefault(),
                ReversedBy = db.StockTransfers.Where(o => o.ReversesTransferId == x.Id).Select(o => new { o.Id, o.TransferNumber }).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (t is null)
        {
            return null;
        }

        var lines = await db.StockTransferLines.AsNoTracking().IgnoreQueryFilters().Where(l => l.StockTransferId == id).OrderBy(l => l.Id)
            .Select(l => new StockTransferLineView(l.Variant!.Sku, l.Variant.Product!.Name, l.Variant.Color!.Name, l.Variant.Size!.Name, l.Quantity, l.UnitCost,
                db.StockBalances.Where(b => b.VariantId == l.VariantId && b.WarehouseId == t.FromWarehouseId).Select(b => (int?)b.QuantityOnHand).FirstOrDefault() ?? 0,
                db.StockBalances.Where(b => b.VariantId == l.VariantId && b.WarehouseId == t.ToWarehouseId).Select(b => (int?)b.QuantityOnHand).FirstOrDefault() ?? 0))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var names = t.CompletedById is null ? new Dictionary<string, string>() : await userNames.GetAsync([t.CompletedById], cancellationToken).ConfigureAwait(false);
        return new StockTransferDetails(t.Id, t.TransferNumber, calendar.ToLocalTime(t.CompletedAt),
            t.CompletedById is null ? null : names.GetValueOrDefault(t.CompletedById), t.FromWarehouseId, t.From, t.ToWarehouseId, t.To, t.Notes,
            t.ReversesTransferId, t.ReversesNumber, t.ReversedBy?.Id, t.ReversedBy?.TransferNumber,
            t.ReversesTransferId is null && t.ReversedBy is null, lines);
    }

    private async Task<Result<int>> PostAsync(int fromId, int toId, IReadOnlyList<(int VariantId, string Sku, int Quantity)> lines, string? notes,
        int? reverses, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var ids = lines.Select(l => l.VariantId).ToList();
        var costs = await db.ProductVariants.IgnoreQueryFilters().Where(v => ids.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.AverageCost, cancellationToken).ConfigureAwait(false);
        var transfer = new StockTransfer
        {
            TransferNumber = await numbers.NextAsync(DocumentType.StockTransfer, cancellationToken).ConfigureAwait(false),
            FromWarehouseId = fromId,
            ToWarehouseId = toId,
            Notes = notes,
            CompletedAt = clock.UtcNow,
            CompletedById = currentUser.UserId,
            ReversesTransferId = reverses,
        };
        foreach (var line in lines)
        {
            transfer.Lines.Add(new StockTransferLine { VariantId = line.VariantId, Quantity = line.Quantity, UnitCost = costs[line.VariantId] });
        }

        db.StockTransfers.Add(transfer);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Every stock row in (variant, warehouse) order: the same order for every document, whatever its direction.
        var moves = transfer.Lines
            .SelectMany(l => new[] { (Line: l, WarehouseId: fromId, Out: true), (Line: l, WarehouseId: toId, Out: false) })
            .OrderBy(m => m.Line.VariantId).ThenBy(m => m.WarehouseId);
        foreach (var (line, warehouseId, isOut) in moves)
        {
            var movement = new StockMovement(line.VariantId, warehouseId, line.Quantity, isOut ? StockTransactionType.TransferOut : StockTransactionType.TransferIn,
                StockSourceType.StockTransfer, transfer.Id, line.Id, line.UnitCost, transfer.TransferNumber);
            var moved = isOut
                ? await stock.DecreaseAsync(movement, cancellationToken).ConfigureAwait(false)
                : await stock.IncreaseAsync(movement, cancellationToken).ConfigureAwait(false);
            if (moved.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                var sku = lines.First(l => l.VariantId == line.VariantId).Sku;
                return moved.Errors[0].Code == StockErrors.Insufficient
                    ? Result<int>.Fail(StockTransferErrors.Insufficient, $"There aren't {line.Quantity} of {sku} in the warehouse they would leave. Nothing was moved.")
                    : Result<int>.Fail(moved.Errors[0]);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(transfer.Id);
    }
}
