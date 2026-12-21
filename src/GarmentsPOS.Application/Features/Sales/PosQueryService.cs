using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Sales;

public sealed record PosVariant(int Id, string Sku, string? Barcode, string ColorName, string? ColorHex, string SizeName, decimal Price, int Available);

/// <summary>A product card on the POS; <paramref name="ImageId"/> is its main photo, if any.</summary>
public sealed record PosProduct(int Id, string Name, string StyleCode, string CategoryName, IReadOnlyList<PosVariant> Variants, int? ImageId = null);

public sealed record PosCategory(int Id, string Name);

/// <summary>What the POS product search asks for.</summary>
public sealed record PosSearch(string? Term, int? CategoryId = null, int? ItemGroupId = null, bool InStockOnly = false);

/// <summary>An item group (Menswear, Womenswear, …) as a filter pill on the POS.</summary>
public sealed record PosItemGroup(int Id, string Name);

public sealed record PosPaymentMethod(int Id, string Name, bool IsCash, bool RequiresReference, string Code = "");

/// <summary>The cashier's open register, as the POS screen needs it.</summary>
public sealed record PosSession(int SessionId, string RegisterName, int WarehouseId, string WarehouseName);

/// <summary>
/// Look-ups for the POS screen (POS-03): products and their size/colour variants with stock in the register's
/// warehouse, and exact barcode/SKU scans. Only active variants of active products are offered.
/// </summary>
public sealed class PosQueryService(IApplicationDbContext db, ICurrentUser currentUser)
{
    public const int MaxResults = 24;

    public async Task<PosSession?> MySessionAsync(CancellationToken cancellationToken = default) =>
        currentUser.EmployeeId is not { } employeeId
            ? null
            : await db.CashRegisterSessions.AsNoTracking()
                .Where(s => s.OpenedByEmployeeId == employeeId && s.Status == CashRegisterSessionStatus.Open)
                .Select(s => new PosSession(s.Id, s.CashRegister!.Name, s.CashRegister.WarehouseId, s.CashRegister.Warehouse!.Name))
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<PosPaymentMethod>> PaymentMethodsAsync(CancellationToken cancellationToken = default) =>
        await db.PaymentMethods.AsNoTracking().Where(m => m.IsActive && !m.IsInternal).OrderBy(m => m.SortOrder).ThenBy(m => m.Name)
            .Select(m => new PosPaymentMethod(m.Id, m.Name, m.IsCash, m.RequiresReference, m.Code)).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<PosCategory>> CategoriesAsync(CancellationToken cancellationToken = default) =>
        await db.Categories.AsNoTracking().Where(c => c.IsActive && db.Products.Any(p => p.CategoryId == c.Id && p.IsActive))
            .OrderBy(c => c.Name).Select(c => new PosCategory(c.Id, c.Name)).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>Active item groups that have something to sell, in their set order.</summary>
    public async Task<IReadOnlyList<PosItemGroup>> ItemGroupsAsync(CancellationToken cancellationToken = default) =>
        await db.ItemGroups.AsNoTracking()
            .Where(g => g.IsActive && db.Products.Any(p => p.IsActive && p.Category!.ItemGroupId == g.Id && p.Variants.Any(v => v.IsActive)))
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Name)
            .Select(g => new PosItemGroup(g.Id, g.Name)).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Products matching a name, style code, SKU or barcode, optionally in one category or item group, and optionally
    /// only those with stock in the register's warehouse.
    /// </summary>
    public async Task<IReadOnlyList<PosProduct>> SearchAsync(int warehouseId, string? term, int? categoryId, CancellationToken cancellationToken = default) =>
        await SearchAsync(warehouseId, new PosSearch(term, categoryId), cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<PosProduct>> SearchAsync(int warehouseId, PosSearch query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var term = query.Term;
        var categoryId = query.CategoryId;
        var products = db.Products.AsNoTracking().Where(p => p.IsActive && p.Variants.Any(v => v.IsActive));
        var search = term?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            products = products.Where(p => p.Name.Contains(search) || p.StyleCode.Contains(search)
                || p.Variants.Any(v => v.IsActive && (v.Sku.Contains(search) || v.Barcode == search)));
        }

        if (categoryId is { } category)
        {
            products = products.Where(p => p.CategoryId == category);
        }

        if (query.ItemGroupId is { } group)
        {
            products = products.Where(p => p.Category!.ItemGroupId == group);
        }

        if (query.InStockOnly)
        {
            products = products.Where(p => p.Variants.Any(v => v.IsActive
                && db.StockBalances.Any(b => b.VariantId == v.Id && b.WarehouseId == warehouseId && b.QuantityOnHand > 0)));
        }

        var found = await products.OrderBy(p => p.Name).Take(MaxResults)
            .Select(p => new
            {
                p.Id, p.Name, p.StyleCode, CategoryName = p.Category!.Name,
                ImageId = p.Images.OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder).ThenBy(i => i.Id).Select(i => (int?)i.Id).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var variants = await VariantsAsync(warehouseId, found.Select(p => p.Id).ToList(), null, cancellationToken).ConfigureAwait(false);
        return found.Select(p => new PosProduct(p.Id, p.Name, p.StyleCode, p.CategoryName, variants.GetValueOrDefault(p.Id, []), p.ImageId)).ToList();
    }

    /// <summary>The one active variant whose barcode or SKU is exactly <paramref name="code"/>; null if none.</summary>
    public async Task<(PosProduct Product, PosVariant Variant)?> ScanAsync(int warehouseId, string? code, CancellationToken cancellationToken = default)
    {
        var exact = code?.Trim();
        if (string.IsNullOrEmpty(exact))
        {
            return null;
        }

        var hit = await db.ProductVariants.AsNoTracking()
            .Where(v => v.IsActive && v.Product!.IsActive && (v.Barcode == exact || v.Sku == exact))
            .Select(v => new
            {
                v.Id, v.ProductId, v.Product!.Name, v.Product.StyleCode, CategoryName = v.Product.Category!.Name,
                ImageId = v.Product.Images.OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder).ThenBy(i => i.Id).Select(i => (int?)i.Id).FirstOrDefault(),
            })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (hit is null)
        {
            return null;
        }

        var variants = await VariantsAsync(warehouseId, [hit.ProductId], hit.Id, cancellationToken).ConfigureAwait(false);
        var variant = variants[hit.ProductId].Single();
        return (new PosProduct(hit.ProductId, hit.Name, hit.StyleCode, hit.CategoryName, [variant], hit.ImageId), variant);
    }

    private async Task<Dictionary<int, IReadOnlyList<PosVariant>>> VariantsAsync(int warehouseId, IReadOnlyList<int> productIds, int? onlyVariant, CancellationToken cancellationToken)
    {
        var rows = await db.ProductVariants.AsNoTracking()
            .Where(v => productIds.Contains(v.ProductId) && v.IsActive && (onlyVariant == null || v.Id == onlyVariant))
            .OrderBy(v => v.Color!.Name).ThenBy(v => v.Size!.SortOrder)
            .Select(v => new
            {
                v.ProductId, v.Id, v.Sku, v.Barcode, ColorName = v.Color!.Name, ColorHex = v.Color.HexCode, SizeName = v.Size!.Name, v.SellingPrice,
                Available = db.StockBalances.Where(b => b.VariantId == v.Id && b.WarehouseId == warehouseId).Select(b => (int?)b.QuantityOnHand).FirstOrDefault() ?? 0,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.GroupBy(r => r.ProductId).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<PosVariant>)g.Select(r => new PosVariant(r.Id, r.Sku, r.Barcode, r.ColorName, r.ColorHex, r.SizeName, r.SellingPrice, r.Available)).ToList());
    }
}
