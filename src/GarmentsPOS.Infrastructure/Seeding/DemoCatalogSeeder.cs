using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Infrastructure.Seeding;

/// <summary>
/// Development-only demo catalog (22 products) with opening stock posted through
/// <see cref="OpeningStockService"/>, so the stock ledger reconciles. Idempotent by style code: a product that
/// exists (or was removed) is never recreated, and stock is only posted for products created in this run.
/// Some variants get no stock on purpose, so low-stock lists have something to show. It also adds a demo
/// "Winterwear" item group (Sweaters, Jackets) so the POS group filters have a seasonal example. Opening stock can only
/// be posted before the first sale, so products added to a database that already has sales start with no stock.
/// </summary>
public sealed class DemoCatalogSeeder(AppDbContext db, OpeningStockService openingStock)
{
    public const int DemoReorderLevel = 5;

    public static readonly IReadOnlyList<DemoProduct> Products =
    [
        new("SHR-101", "Oxford cotton shirt", "Shirts", "Nodi Wear", Gender.Men, 1450m, 780m, ["S", "M", "L", "XL", "XXL"], ["White", "Sky Blue", "Navy"]),
        new("SHR-102", "Checked casual shirt", "Shirts", "Nodi Wear", Gender.Men, 1290m, 690m, ["M", "L", "XL"], ["Maroon", "Navy"]),
        new("TSH-201", "Crew-neck cotton tee", "T-Shirts", "Shapla", Gender.Men, 450m, 210m, ["S", "M", "L", "XL"], ["Black", "White", "Grey", "Navy"]),
        new("POL-301", "Piqué polo shirt", "Polo Shirts", "Shapla", Gender.Men, 890m, 430m, ["M", "L", "XL", "XXL"], ["Navy", "Maroon", "White"]),
        new("PNJ-401", "Eid cotton panjabi", "Panjabi", "Nodi Wear", Gender.Men, 2450m, 1250m, ["M", "L", "XL", "XXL"], ["Off White", "Beige", "Olive"]),
        new("TRS-501", "Chino trousers", "Trousers", "Meghna Denim", Gender.Men, 1650m, 820m, ["30", "32", "34", "36"], ["Beige", "Navy", "Charcoal"]),
        new("JNS-502", "Slim-fit jeans", "Jeans", "Meghna Denim", Gender.Men, 1890m, 950m, ["28", "30", "32", "34", "36"], ["Indigo", "Black"]),
        new("KRT-601", "Block-print kurti", "Kurti", "Shapla", Gender.Women, 1350m, 640m, ["S", "M", "L", "XL"], ["Mustard", "Pink", "Green"]),
        new("SKM-602", "Three-piece salwar kameez", "Salwar Kameez", "Shapla", Gender.Women, 3250m, 1700m, ["M", "L", "XL"], ["Maroon", "Navy"]),
        new("TOP-603", "Georgette top", "Tops", "Shapla", Gender.Women, 990m, 460m, ["S", "M", "L"], ["Black", "White", "Pink"]),
        new("SAR-604", "Tangail cotton saree", "Saree", "Nodi Wear", Gender.Women, 2850m, 1500m, ["Free Size"], ["Red", "Green", "Mustard", "Maroon"]),
        new("LEG-605", "Cotton leggings", "Leggings", "Shapla", Gender.Women, 390m, 170m, ["S", "M", "L", "XL"], ["Black", "Navy", "Grey"]),
        new("KID-701", "Boys' check shirt", "Boys' Shirts", "Kids Corner", Gender.Kids, 690m, 320m, ["4Y", "6Y", "8Y", "10Y"], ["Sky Blue", "Red"]),
        new("KID-702", "Girls' party frock", "Girls' Frocks", "Kids Corner", Gender.Kids, 1490m, 720m, ["2Y", "4Y", "6Y", "8Y"], ["Pink", "White"]),
        new("ACC-801", "Leather belt", "Belts", "Nodi Wear", Gender.Men, 650m, 290m, ["30", "32", "34", "36", "38"], ["Black", "Brown"]),
        new("ACC-802", "Cotton cap", "Caps", "Shapla", Gender.Unisex, 350m, 140m, ["Free Size"], ["Black", "Navy", "Olive"]),
        new("SHR-103", "Slim-fit Oxford shirt", "Shirts", "Nodi Wear", Gender.Men, 1650m, 860m, ["S", "M", "L", "XL", "XXL"], ["White", "Sky Blue", "Charcoal"]),
        new("JNS-503", "Selvedge denim jeans", "Jeans", "Meghna Denim", Gender.Men, 3450m, 1850m, ["30", "32", "34", "36"], ["Indigo", "Black"]),
        new("SWT-901", "Merino wool sweater", "Sweaters", "Nodi Wear", Gender.Unisex, 2950m, 1600m, ["S", "M", "L", "XL"], ["Navy", "Charcoal", "Olive", "Maroon"]),
        new("JKT-902", "Quilted puffer jacket", "Jackets", "Shapla", Gender.Unisex, 3850m, 2100m, ["M", "L", "XL", "XXL"], ["Black", "Olive", "Navy"]),
        new("SCF-803", "Pashmina-blend scarf", "Scarves", "Shapla", Gender.Women, 890m, 420m, ["Free Size"], ["Maroon", "Beige", "Grey"]),
        new("KID-703", "Kids' fleece set", "Kids' Sets", "Kids Corner", Gender.Kids, 1250m, 620m, ["4Y", "6Y", "8Y", "10Y"], ["Red", "Navy"]),
    ];

    /// <summary>The demo-only item group and its categories (the starter groups come from ReferenceDataSeeder).</summary>
    public const string DemoGroup = "Winterwear";

    private static readonly (string Name, SizeGroup Sizes)[] DemoCategories = [("Sweaters", SizeGroup.Alpha), ("Jackets", SizeGroup.Alpha)];

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        await EnsureDemoGroupAsync(cancellationToken).ConfigureAwait(false);
        var created = new List<(Product Product, DemoProduct Demo)>();
        foreach (var demo in Products)
        {
            if (await db.Products.IgnoreQueryFilters().AnyAsync(p => p.StyleCode == demo.StyleCode, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            if (await BuildAsync(demo, cancellationToken).ConfigureAwait(false) is { } product)
            {
                db.Products.Add(product);
                created.Add((product, demo));
            }
        }

        if (created.Count == 0)
        {
            return;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        if (!await openingStock.IsOpenAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var warehouses = await db.Warehouses.AsNoTracking().Where(w => w.IsActive).Select(w => new { w.Id, w.Code })
            .ToDictionaryAsync(w => w.Code, w => w.Id, StringComparer.Ordinal, cancellationToken).ConfigureAwait(false);
        foreach (var (code, maxQuantity) in new[] { ("MAIN", 24), ("BACK", 12) })
        {
            if (!warehouses.TryGetValue(code, out var warehouseId))
            {
                continue;
            }

            var lines = created
                .SelectMany(c => c.Product.Variants.Select(v => new OpeningStockLine(v.Id, DemoQuantity(v.Sku, code, maxQuantity), c.Demo.UnitCost)))
                .Where(l => l.Quantity > 0)
                .ToList();
            var result = await openingStock.PostAsync(new OpeningStockInput(warehouseId, lines, "Demo opening stock"), cancellationToken).ConfigureAwait(false);
            if (result.IsFailure)
            {
                throw new InvalidOperationException($"Could not post demo opening stock: {result.Errors[0].Message}");
            }
        }
    }

    /// <summary>Adds the Winterwear group and its categories once; never recreates them after the shop removes them.</summary>
    private async Task EnsureDemoGroupAsync(CancellationToken cancellationToken)
    {
        if (await db.ItemGroups.IgnoreQueryFilters().AnyAsync(g => g.Name == DemoGroup, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var group = new ItemGroup { Name = DemoGroup, Description = "Sweaters, jackets and other cold-weather wear", SortOrder = 35 };
        foreach (var (name, sizes) in DemoCategories)
        {
            if (!await db.Categories.IgnoreQueryFilters().AnyAsync(c => c.Name == name, cancellationToken).ConfigureAwait(false))
            {
                group.Categories.Add(new Category { Name = name, SizeGroup = sizes });
            }
        }

        db.ItemGroups.Add(group);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A stable, varied quantity per SKU and warehouse; about one in five is 0 (out of stock there).</summary>
    public static int DemoQuantity(string sku, string warehouseCode, int max)
    {
        ArgumentNullException.ThrowIfNull(sku);
        ArgumentNullException.ThrowIfNull(warehouseCode);
        var hash = 17;
        foreach (var c in sku + "@" + warehouseCode)
        {
            hash = unchecked((hash * 31) + c);
        }

        var value = (int)((uint)hash % (uint)(max + 1));
        return value < max / 5 ? 0 : value;
    }

    private async Task<Product?> BuildAsync(DemoProduct demo, CancellationToken cancellationToken)
    {
        var category = await db.Categories.Where(c => c.Name == demo.Category && c.IsActive)
            .Select(c => new { c.Id, c.SizeGroup }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (category is null)
        {
            return null; // the shop removed or renamed the starter category
        }

        var sizes = await db.Sizes.Where(s => s.SizeGroup == category.SizeGroup && demo.Sizes.Contains(s.Name) && s.IsActive)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var colors = await db.Colors.Where(c => demo.Colors.Contains(c.Name) && c.IsActive).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (sizes.Count == 0 || colors.Count == 0)
        {
            return null;
        }

        var product = new Product
        {
            Name = demo.Name,
            StyleCode = demo.StyleCode,
            CategoryId = category.Id,
            Brand = await BrandAsync(demo.Brand, cancellationToken).ConfigureAwait(false),
            Gender = demo.Gender,
            DefaultSellingPrice = demo.Price,
        };
        foreach (var color in colors.OrderBy(c => c.Name))
        {
            foreach (var size in sizes.OrderBy(s => s.SortOrder))
            {
                product.Variants.Add(new ProductVariant
                {
                    Size = size,
                    Color = color,
                    Sku = ProductCodes.Sku(demo.StyleCode, color.Name, size.Name),
                    SellingPrice = demo.Price,
                    ReorderLevel = DemoReorderLevel,
                });
            }
        }

        return product;
    }

    private async Task<Brand?> BrandAsync(string name, CancellationToken cancellationToken)
    {
        var local = db.Brands.Local.FirstOrDefault(b => b.Name == name);
        if (local is not null)
        {
            return local.IsDeleted ? null : local;
        }

        var existing = await db.Brands.IgnoreQueryFilters().FirstOrDefaultAsync(b => b.Name == name, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            return existing.IsDeleted ? null : existing;
        }

        var brand = new Brand { Name = name };
        db.Brands.Add(brand);
        return brand;
    }

    public sealed record DemoProduct(
        string StyleCode,
        string Name,
        string Category,
        string Brand,
        Gender Gender,
        decimal Price,
        decimal UnitCost,
        string[] Sizes,
        string[] Colors);
}
