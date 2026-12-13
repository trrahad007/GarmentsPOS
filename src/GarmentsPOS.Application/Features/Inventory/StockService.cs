using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Inventory;

/// <summary>
/// The only code that changes stock (docs/DATABASE_DESIGN.md §5). Every change is one atomic conditional UPDATE of
/// the variant's <see cref="StockBalance"/> plus one append-only <see cref="StockTransaction"/>, so two tills can
/// never sell the same last item and the ledger always adds up to the balance.
/// </summary>
/// <remarks>
/// Callers must open the database transaction that also saves their document (sale, receipt …) and process
/// lines ordered by variant id. Each call saves the context, which includes the caller's pending changes; nothing
/// is final until the caller commits.
/// </remarks>
public sealed class StockService(IApplicationDbContext db, IStockBalanceRows balanceRows, IClock clock, ICurrentUser currentUser)
{
    /// <summary>Adds stock (receipts, returns, adjustments in, opening balances …).</summary>
    public async Task<Result<StockMovementResult>> IncreaseAsync(StockMovement movement, CancellationToken cancellationToken = default)
    {
        Validate(movement, increase: true);

        if (await WarehouseErrorAsync(movement.WarehouseId, cancellationToken).ConfigureAwait(false) is { } warehouseError)
        {
            return Result<StockMovementResult>.Fail(warehouseError);
        }

        if (!await db.ProductVariants.AnyAsync(v => v.Id == movement.VariantId, cancellationToken).ConfigureAwait(false))
        {
            return Result<StockMovementResult>.Fail(StockErrors.Variant, "That item no longer exists in the catalog.");
        }

        var now = clock.UtcNow;
        if (await AddToBalanceAsync(movement, now, cancellationToken).ConfigureAwait(false) == 0)
        {
            await balanceRows.EnsureAsync(movement.VariantId, movement.WarehouseId, cancellationToken).ConfigureAwait(false);
            if (await AddToBalanceAsync(movement, now, cancellationToken).ConfigureAwait(false) == 0)
            {
                throw new InvalidOperationException($"Could not create the stock balance for variant {movement.VariantId} in warehouse {movement.WarehouseId}.");
            }
        }

        return Result<StockMovementResult>.Success(await RecordAsync(movement, movement.Quantity, now, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Removes stock (sales, purchase returns, adjustments out …). Fails without changing anything when stock is short.</summary>
    public async Task<Result<StockMovementResult>> DecreaseAsync(StockMovement movement, CancellationToken cancellationToken = default)
    {
        Validate(movement, increase: false);

        if (await WarehouseErrorAsync(movement.WarehouseId, cancellationToken).ConfigureAwait(false) is { } warehouseError)
        {
            return Result<StockMovementResult>.Fail(warehouseError);
        }

        var now = clock.UtcNow;
        var quantity = movement.Quantity;

        // One atomic statement: the row lock serialises competing tills, and the WHERE clause refuses to go below zero.
        var updated = await db.StockBalances
            .Where(b => b.VariantId == movement.VariantId && b.WarehouseId == movement.WarehouseId && b.QuantityOnHand >= quantity)
            .ExecuteUpdateAsync(
                s => s.SetProperty(b => b.QuantityOnHand, b => b.QuantityOnHand - quantity).SetProperty(b => b.LastMovementAt, now),
                cancellationToken)
            .ConfigureAwait(false);

        if (updated == 0)
        {
            var available = await GetOnHandAsync(movement.VariantId, movement.WarehouseId, cancellationToken).ConfigureAwait(false);
            var sku = await db.ProductVariants.IgnoreQueryFilters().Where(v => v.Id == movement.VariantId).Select(v => v.Sku)
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? $"item {movement.VariantId}";
            return Result<StockMovementResult>.Fail(
                StockErrors.Insufficient,
                $"Not enough stock of {sku}: {available} available, {quantity} needed.");
        }

        return Result<StockMovementResult>.Success(await RecordAsync(movement, -quantity, now, cancellationToken).ConfigureAwait(false));
    }

    public async Task<int> GetOnHandAsync(int variantId, int warehouseId, CancellationToken cancellationToken = default) =>
        await db.StockBalances.AsNoTracking()
            .Where(b => b.VariantId == variantId && b.WarehouseId == warehouseId)
            .Select(b => (int?)b.QuantityOnHand)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? 0;

    /// <summary>Balances that don't equal the sum of their ledger rows. Always empty unless something bypassed this service.</summary>
    public async Task<IReadOnlyList<StockMismatch>> FindMismatchesAsync(CancellationToken cancellationToken = default)
    {
        var balances = await db.StockBalances.AsNoTracking()
            .Select(b => new { b.VariantId, b.WarehouseId, b.QuantityOnHand })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var ledger = await db.StockTransactions.AsNoTracking()
            .GroupBy(t => new { t.VariantId, t.WarehouseId })
            .Select(g => new { g.Key.VariantId, g.Key.WarehouseId, Total = g.Sum(t => t.QuantityChange) })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var totals = ledger.ToDictionary(l => (l.VariantId, l.WarehouseId), l => l.Total);
        var mismatches = balances
            .Select(b => new StockMismatch(b.VariantId, b.WarehouseId, b.QuantityOnHand, totals.GetValueOrDefault((b.VariantId, b.WarehouseId))))
            .Where(m => m.QuantityOnHand != m.LedgerTotal)
            .ToList();
        var balanceKeys = balances.Select(b => (b.VariantId, b.WarehouseId)).ToHashSet();
        mismatches.AddRange(ledger.Where(l => !balanceKeys.Contains((l.VariantId, l.WarehouseId)) && l.Total != 0)
            .Select(l => new StockMismatch(l.VariantId, l.WarehouseId, 0, l.Total)));
        return mismatches.OrderBy(m => m.VariantId).ThenBy(m => m.WarehouseId).ToList();
    }

    private void Validate(StockMovement movement, bool increase)
    {
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(movement.Quantity);
        if (StockTransactionTypes.Increases(movement.Type) != increase)
        {
            throw new ArgumentException($"{movement.Type} movements {(increase ? "remove" : "add")} stock; use {(increase ? nameof(DecreaseAsync) : nameof(IncreaseAsync))}.", nameof(movement));
        }

        if (movement.UnitCost is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(movement), "Unit cost can't be negative.");
        }

        if (movement.Notes is { Length: > StockTransaction.NotesLength })
        {
            throw new ArgumentException($"Notes are limited to {StockTransaction.NotesLength} characters.", nameof(movement));
        }

        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "Stock changes must run inside the caller's database transaction, together with the document that causes them.");
        }
    }

    private async Task<Error?> WarehouseErrorAsync(int warehouseId, CancellationToken cancellationToken)
    {
        var active = await db.Warehouses.Where(w => w.Id == warehouseId).Select(w => (bool?)w.IsActive)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return active switch
        {
            null => new Error(StockErrors.Warehouse, "That warehouse doesn't exist."),
            false => new Error(StockErrors.Warehouse, "That warehouse is inactive. Reactivate it before moving stock."),
            true => null,
        };
    }

    private Task<int> AddToBalanceAsync(StockMovement movement, DateTime now, CancellationToken cancellationToken)
    {
        var quantity = movement.Quantity;
        return db.StockBalances
            .Where(b => b.VariantId == movement.VariantId && b.WarehouseId == movement.WarehouseId)
            .ExecuteUpdateAsync(
                s => s.SetProperty(b => b.QuantityOnHand, b => b.QuantityOnHand + quantity).SetProperty(b => b.LastMovementAt, now),
                cancellationToken);
    }

    private async Task<StockMovementResult> RecordAsync(StockMovement movement, int change, DateTime now, CancellationToken cancellationToken)
    {
        // Our UPDATE holds the row lock until the caller commits, so this read sees exactly our result.
        var balanceAfter = await GetOnHandAsync(movement.VariantId, movement.WarehouseId, cancellationToken).ConfigureAwait(false);
        var transaction = new StockTransaction
        {
            VariantId = movement.VariantId,
            WarehouseId = movement.WarehouseId,
            TransactionType = movement.Type,
            QuantityChange = change,
            BalanceAfter = balanceAfter,
            UnitCost = movement.UnitCost,
            SourceType = movement.SourceType,
            SourceId = movement.SourceId,
            SourceLineId = movement.SourceLineId,
            Notes = string.IsNullOrWhiteSpace(movement.Notes) ? null : movement.Notes.Trim(),
            OccurredAt = now,
            CreatedById = currentUser.UserId,
        };
        db.StockTransactions.Add(transaction);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new StockMovementResult(transaction.Id, balanceAfter);
    }
}
