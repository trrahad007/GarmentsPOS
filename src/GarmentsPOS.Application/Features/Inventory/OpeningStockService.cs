using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Inventory;

/// <summary>
/// Opening stock: the counted quantities a shop starts with, posted as <see cref="StockTransactionType.OpeningBalance"/>
/// movements through <see cref="StockService"/> so the ledger reconciles from day one. A setup task
/// (docs/BUSINESS_WORKFLOWS.md): closed once anything has been sold, and only for variants with no movements yet in
/// that warehouse; later corrections are stock adjustments.
/// </summary>
public sealed class OpeningStockService(IApplicationDbContext db, StockService stock)
{
    public const int MaxQuantity = 100_000;
    public const decimal MaxUnitCost = 9_999_999.9999m;

    /// <summary>Opening stock can be entered until the first sale.</summary>
    public async Task<bool> IsOpenAsync(CancellationToken cancellationToken = default) =>
        !await db.StockTransactions.AnyAsync(t => t.TransactionType == StockTransactionType.Sale, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<WarehouseOption>> WarehousesAsync(CancellationToken cancellationToken = default) =>
        await db.Warehouses.AsNoTracking().Where(w => w.IsActive)
            .OrderByDescending(w => w.IsDefault).ThenBy(w => w.Name)
            .Select(w => new WarehouseOption(w.Id, w.Code, w.Name, w.IsDefault))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>The product's variants with their stock in one warehouse (the default when none is given).</summary>
    public async Task<OpeningStockSheet?> GetSheetAsync(int productId, int? warehouseId, CancellationToken cancellationToken = default)
    {
        var product = await db.Products.AsNoTracking().Where(p => p.Id == productId)
            .Select(p => new { p.Id, p.Name, p.StyleCode })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var warehouses = await WarehousesAsync(cancellationToken).ConfigureAwait(false);
        var warehouse = warehouses.FirstOrDefault(w => w.Id == warehouseId) ?? warehouses.FirstOrDefault(w => w.IsDefault) ?? warehouses.FirstOrDefault();
        if (product is null || warehouse is null)
        {
            return null;
        }

        var whId = warehouse.Id;
        var rows = await db.ProductVariants.AsNoTracking().Where(v => v.ProductId == productId)
            .OrderBy(v => v.Color!.Name).ThenBy(v => v.Size!.SortOrder).ThenBy(v => v.Size!.Name)
            .Select(v => new OpeningStockRow(
                v.Id,
                v.Sku,
                v.Color!.Name,
                v.Color.HexCode,
                v.Size!.Name,
                db.StockBalances.Where(b => b.VariantId == v.Id && b.WarehouseId == whId).Select(b => b.QuantityOnHand).FirstOrDefault(),
                db.StockTransactions.Any(t => t.VariantId == v.Id && t.WarehouseId == whId),
                v.IsActive,
                v.AverageCost))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return new OpeningStockSheet(product.Id, product.Name, product.StyleCode, warehouse, warehouses, rows,
            await IsOpenAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Posts all lines with a quantity in one transaction (lines with quantity 0 are ignored). Any problem posts nothing.
    /// A unit cost also feeds the variant's weighted average cost.
    /// </summary>
    public async Task<Result<OpeningStockPosted>> PostAsync(OpeningStockInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var lines = input.Lines.Where(l => l.Quantity != 0).ToList();
        if (lines.Count == 0)
        {
            return Fail("opening.empty", "Enter a quantity for at least one item.");
        }

        if (lines.Any(l => l.Quantity is < 0 or > MaxQuantity))
        {
            return Fail("opening.quantity", $"Quantities must be whole numbers from 1 to {MaxQuantity:N0}.");
        }

        if (lines.Any(l => l.UnitCost is < 0 or > MaxUnitCost || (l.UnitCost is { } c && decimal.Round(c, 4) != c)))
        {
            return Fail("opening.cost", "Unit costs must be between 0 and 9,999,999.9999, with at most 4 decimal places.");
        }

        if (lines.GroupBy(l => l.VariantId).Any(g => g.Count() > 1))
        {
            return Fail("opening.duplicate", "Each item can appear only once.");
        }

        var notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        if (notes is { Length: > StockTransaction.NotesLength })
        {
            return Fail("opening.notes", $"Use {StockTransaction.NotesLength} characters or fewer for the note.");
        }

        if (!await IsOpenAsync(cancellationToken).ConfigureAwait(false))
        {
            return Fail("opening.closed", "Opening stock is closed because sales have started. Use a stock adjustment instead.");
        }

        var warehouse = await db.Warehouses.AsNoTracking().Where(w => w.Id == input.WarehouseId)
            .Select(w => new { w.Name, w.IsActive }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (warehouse is not { IsActive: true })
        {
            return Fail("opening.warehouse", "Choose an active warehouse.");
        }

        var ids = lines.Select(l => l.VariantId).ToList();
        var variants = await db.ProductVariants.Where(v => ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, cancellationToken).ConfigureAwait(false);
        if (variants.Count != ids.Count)
        {
            return Fail("opening.variant", "Some items no longer exist. Reload the page and try again.");
        }

        if (variants.Values.FirstOrDefault(v => !v.IsActive) is { } inactive)
        {
            return Fail("opening.inactive", $"{inactive.Sku} is inactive. Activate it before entering stock.");
        }

        var started = await db.StockTransactions.Where(t => t.WarehouseId == input.WarehouseId && ids.Contains(t.VariantId))
            .Select(t => t.VariantId).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
        if (started.Count > 0)
        {
            var skus = string.Join(", ", started.Order().Take(3).Select(id => variants[id].Sku));
            return Fail("opening.has_history", $"{skus}{(started.Count > 3 ? " and others" : string.Empty)} already have stock movements in {warehouse.Name}. Correct them with a stock adjustment.");
        }

        var onHandAll = await db.StockBalances.Where(b => ids.Contains(b.VariantId))
            .GroupBy(b => b.VariantId).Select(g => new { VariantId = g.Key, Total = g.Sum(b => b.QuantityOnHand) })
            .ToDictionaryAsync(x => x.VariantId, x => x.Total, cancellationToken).ConfigureAwait(false);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var line in lines.OrderBy(l => l.VariantId))
        {
            if (line.UnitCost is { } cost)
            {
                UpdateAverageCost(variants[line.VariantId], onHandAll.GetValueOrDefault(line.VariantId), line.Quantity, cost);
            }

            var result = await stock.IncreaseAsync(
                new StockMovement(line.VariantId, input.WarehouseId, line.Quantity, StockTransactionType.OpeningBalance, StockSourceType.OpeningBalance,
                    UnitCost: line.UnitCost, Notes: notes),
                cancellationToken).ConfigureAwait(false);
            if (result.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return Result<OpeningStockPosted>.Fail(result.Errors[0]);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result<OpeningStockPosted>.Success(new OpeningStockPosted(lines.Count, lines.Sum(l => l.Quantity)));
    }

    /// <summary>Weighted average across all warehouses: (onHand × oldAvg + qty × cost) / (onHand + qty).</summary>
    private static void UpdateAverageCost(ProductVariant variant, int onHandAllWarehouses, int quantity, decimal unitCost)
    {
        var onHand = Math.Max(onHandAllWarehouses, 0);
        variant.AverageCost = decimal.Round((onHand * variant.AverageCost + quantity * unitCost) / (onHand + quantity), 4, MidpointRounding.AwayFromZero);
    }

    private static Result<OpeningStockPosted> Fail(string code, string message) => Result<OpeningStockPosted>.Fail(code, message);
}
