using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Time;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Inventory;

/// <summary>
/// Read-only stock views (INV-03): stock by product, by size and colour, by warehouse; movement history; low stock.
/// "Low" means at or below the variant's reorder level; only active variants of active products count as low or out.
/// Money is totalled in memory because SQLite (used by tests) can't sum decimals.
/// </summary>
public sealed class StockQueryService(IApplicationDbContext db, IBusinessCalendar calendar, IUserNames userNames)
{
    public async Task<PagedResult<StockProductRow>> ListProductsAsync(StockProductQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var warehouseId = query.WarehouseId;
        var balances = db.StockBalances.Where(b => warehouseId == null || b.WarehouseId == warehouseId);
        var products = db.Products.AsNoTracking();

        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            products = products.Where(p => p.Name.Contains(search) || p.StyleCode.Contains(search) || p.Variants.Any(v => v.Sku.Contains(search) || v.Barcode == search));
        }

        if (query.CategoryId is { } categoryId)
        {
            products = products.Where(p => p.CategoryId == categoryId);
        }

        if (query.LowOnly)
        {
            products = products.Where(p => p.IsActive && p.Variants.Any(v => v.IsActive
                && (balances.Where(b => b.VariantId == v.Id).Sum(b => (int?)b.QuantityOnHand) ?? 0) <= v.ReorderLevel));
        }

        var page = await products
            .OrderBy(p => p.Name).ThenBy(p => p.StyleCode)
            .Select(p => new
            {
                p.Id, p.Name, p.StyleCode, CategoryName = p.Category!.Name, p.IsActive,
                Variants = p.Variants.Select(v => new
                {
                    v.IsActive, v.ReorderLevel, v.AverageCost,
                    OnHand = balances.Where(b => b.VariantId == v.Id).Sum(b => (int?)b.QuantityOnHand) ?? 0,
                }).ToList(),
            })
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken)
            .ConfigureAwait(false);

        return Map(page, p => new StockProductRow(
            p.Id, p.Name, p.StyleCode, p.CategoryName, p.IsActive,
            p.Variants.Count,
            p.Variants.Sum(v => v.OnHand),
            p.IsActive ? p.Variants.Count(v => v.IsActive && StockLevels.Of(v.OnHand, v.ReorderLevel) == StockLevel.Low) : 0,
            p.IsActive ? p.Variants.Count(v => v.IsActive && v.OnHand <= 0) : 0,
            p.Variants.Sum(v => v.OnHand * v.AverageCost)));
    }

    public async Task<ProductStock?> GetProductAsync(int productId, CancellationToken cancellationToken = default)
    {
        var product = await db.Products.AsNoTracking().Where(p => p.Id == productId)
            .Select(p => new { p.Id, p.Name, p.StyleCode, CategoryName = p.Category!.Name })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (product is null)
        {
            return null;
        }

        var variants = await db.ProductVariants.AsNoTracking().Where(v => v.ProductId == productId)
            .OrderBy(v => v.Color!.Name).ThenBy(v => v.Size!.SortOrder).ThenBy(v => v.Size!.Name)
            .Select(v => new { v.Id, v.Sku, v.SizeId, SizeName = v.Size!.Name, SizeOrder = v.Size.SortOrder, v.ColorId, ColorName = v.Color!.Name, v.Color.HexCode, v.ReorderLevel, v.IsActive, v.AverageCost })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var ids = variants.Select(v => v.Id).ToList();
        var balances = await db.StockBalances.AsNoTracking().Where(b => ids.Contains(b.VariantId))
            .Select(b => new { b.VariantId, b.WarehouseId, b.QuantityOnHand })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var warehouses = await WarehousesAsync(balances.Select(b => b.WarehouseId), cancellationToken).ConfigureAwait(false);

        var rows = variants
            .Select(v => new VariantStock(v.Id, v.Sku, v.SizeId, v.SizeName, v.ColorId, v.ColorName, v.HexCode, v.ReorderLevel, v.IsActive, v.AverageCost,
                balances.Where(b => b.VariantId == v.Id).ToDictionary(b => b.WarehouseId, b => b.QuantityOnHand)))
            .ToList();
        var sizes = variants.GroupBy(v => v.SizeId).Select(g => g.First())
            .OrderBy(v => v.SizeOrder).ThenBy(v => v.SizeName, StringComparer.Ordinal)
            .Select(v => new SizeColumn(v.SizeId, v.SizeName)).ToList();
        var colors = variants.GroupBy(v => v.ColorId).Select(g => g.First())
            .OrderBy(v => v.ColorName, StringComparer.Ordinal)
            .Select(v => new ColorRow(v.ColorId, v.ColorName, v.HexCode)).ToList();
        return new ProductStock(product.Id, product.Name, product.StyleCode, product.CategoryName, warehouses, sizes, colors, rows);
    }

    public async Task<PagedResult<MovementRow>> ListMovementsAsync(MovementQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var movements = db.StockTransactions.AsNoTracking();

        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            movements = movements.Where(t => t.Variant!.Sku.Contains(search) || t.Variant.Product!.Name.Contains(search) || t.Variant.Barcode == search);
        }

        if (query.WarehouseId is { } warehouseId)
        {
            movements = movements.Where(t => t.WarehouseId == warehouseId);
        }

        if (query.Type is { } type)
        {
            movements = movements.Where(t => t.TransactionType == type);
        }

        if (query.VariantId is { } variantId)
        {
            movements = movements.Where(t => t.VariantId == variantId);
        }

        var (from, to) = (query.From, query.To) is ({ } f, { } t2) && f > t2 ? (query.To, query.From) : (query.From, query.To);
        if (from is { } fromDate)
        {
            var start = calendar.ToUtcRange(new DateRange(fromDate, fromDate)).StartUtc;
            movements = movements.Where(t => t.OccurredAt >= start);
        }

        if (to is { } toDate)
        {
            var end = calendar.ToUtcRange(new DateRange(toDate, toDate)).EndUtcExclusive;
            movements = movements.Where(t => t.OccurredAt < end);
        }

        var page = await movements
            .OrderByDescending(t => t.OccurredAt).ThenByDescending(t => t.Id)
            .Select(t => new
            {
                t.Id, t.OccurredAt, t.VariantId,
                ProductId = t.Variant == null ? 0 : t.Variant.ProductId,
                ProductName = t.Variant == null ? "Removed item" : t.Variant.Product!.Name,
                Sku = t.Variant == null ? "—" : t.Variant.Sku,
                WarehouseName = t.Warehouse!.Name,
                t.TransactionType, t.QuantityChange, t.BalanceAfter, t.UnitCost, t.SourceType, t.SourceId, t.Notes, t.CreatedById,
            })
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken)
            .ConfigureAwait(false);

        var names = await userNames.GetAsync(page.Items.Where(i => i.CreatedById != null).Select(i => i.CreatedById!).ToList(), cancellationToken).ConfigureAwait(false);
        return Map(page, t => new MovementRow(
            t.Id, calendar.ToLocalTime(t.OccurredAt), t.VariantId, t.ProductId, t.ProductName, t.Sku, t.WarehouseName,
            t.TransactionType, t.QuantityChange, t.BalanceAfter, t.UnitCost, t.SourceType, t.SourceId, t.Notes,
            t.CreatedById is null ? null : names.GetValueOrDefault(t.CreatedById)));
    }

    public Task<PagedResult<LowStockRow>> ListLowStockAsync(LowStockQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return LowStock(query.Search, query.WarehouseId)
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken);
    }

    public async Task<StockSummary> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        var perVariant = await db.ProductVariants.AsNoTracking()
            .Select(v => new
            {
                Active = v.IsActive && v.Product!.IsActive,
                v.ReorderLevel,
                v.AverageCost,
                OnHand = db.StockBalances.Where(b => b.VariantId == v.Id).Sum(b => (int?)b.QuantityOnHand) ?? 0,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var recent = await ListMovementsAsync(new MovementQuery(PageSize: 6), cancellationToken).ConfigureAwait(false);
        var low = await LowStock(null, null).Take(6).ToListAsync(cancellationToken).ConfigureAwait(false);

        return new StockSummary(
            perVariant.Sum(v => v.OnHand),
            perVariant.Count(v => v.OnHand > 0),
            perVariant.Count(v => v.Active && StockLevels.Of(v.OnHand, v.ReorderLevel) == StockLevel.Low),
            perVariant.Count(v => v.Active && v.OnHand <= 0),
            perVariant.Sum(v => v.OnHand * v.AverageCost),
            recent.Items,
            low);
    }

    public async Task<IReadOnlyList<WarehouseOption>> WarehousesAsync(CancellationToken cancellationToken = default) =>
        await WarehousesAsync([], cancellationToken).ConfigureAwait(false);

    /// <summary>Active warehouses, plus inactive ones that still hold stock of interest (default first).</summary>
    private async Task<IReadOnlyList<WarehouseOption>> WarehousesAsync(IEnumerable<int> alsoInclude, CancellationToken cancellationToken)
    {
        var extra = alsoInclude.Distinct().ToList();
        return await db.Warehouses.AsNoTracking().Where(w => w.IsActive || extra.Contains(w.Id))
            .OrderByDescending(w => w.IsDefault).ThenBy(w => w.Name)
            .Select(w => new WarehouseOption(w.Id, w.Code, w.Name, w.IsDefault))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Active variants of active products at or below their reorder level, emptiest first.</summary>
    private IQueryable<LowStockRow> LowStock(string? search, int? warehouseId)
    {
        var balances = db.StockBalances.Where(b => warehouseId == null || b.WarehouseId == warehouseId);
        var variants = db.ProductVariants.AsNoTracking().Where(v => v.IsActive && v.Product!.IsActive);
        var term = search?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            variants = variants.Where(v => v.Sku.Contains(term) || v.Product!.Name.Contains(term) || v.Barcode == term);
        }

        return variants
            .Select(v => new
            {
                v.Id, v.ProductId, ProductName = v.Product!.Name, v.Sku, ColorName = v.Color!.Name, SizeName = v.Size!.Name, v.ReorderLevel,
                OnHand = balances.Where(b => b.VariantId == v.Id).Sum(b => (int?)b.QuantityOnHand) ?? 0,
            })
            .Where(x => x.OnHand <= x.ReorderLevel || x.OnHand <= 0)
            .OrderBy(x => x.OnHand > 0).ThenBy(x => x.OnHand - x.ReorderLevel).ThenBy(x => x.Sku)
            .Select(x => new LowStockRow(x.Id, x.ProductId, x.ProductName, x.Sku, x.ColorName, x.SizeName, x.OnHand, x.ReorderLevel));
    }

    private static PagedResult<TOut> Map<TIn, TOut>(PagedResult<TIn> page, Func<TIn, TOut> map) =>
        new(page.Items.Select(map).ToList(), page.Page, page.PageSize, page.TotalCount);
}
