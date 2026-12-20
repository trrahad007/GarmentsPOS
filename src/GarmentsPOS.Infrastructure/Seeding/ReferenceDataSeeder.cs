using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Infrastructure.Seeding;

/// <summary>
/// Starter catalog reference data for every environment: size scales, common garment colours, and item
/// groups with typical categories for a Bangladeshi garment shop. Matched by name, including soft-deleted
/// rows, so an entry the shop removed or renamed is never recreated; everything stays editable in the app.
/// Warehouses ("Main Store", sellable and default; "Back Store") are created only when there are none at all.
/// </summary>
public sealed class ReferenceDataSeeder(AppDbContext db)
{
    private static readonly (SizeGroup Group, string[] Names)[] SizeScales =
    [
        (SizeGroup.Alpha, ["XS", "S", "M", "L", "XL", "XXL", "3XL"]),
        (SizeGroup.Waist, ["28", "30", "32", "34", "36", "38", "40", "42"]),
        (SizeGroup.Kids, ["2Y", "4Y", "6Y", "8Y", "10Y", "12Y", "14Y"]),
        (SizeGroup.Free, ["Free Size"]),
    ];

    private static readonly (string Name, string Hex)[] Colors =
    [
        ("Black", "#111827"), ("White", "#FFFFFF"), ("Off White", "#F5F0E6"), ("Grey", "#9CA3AF"),
        ("Charcoal", "#374151"), ("Navy", "#1E3A8A"), ("Indigo", "#3730A3"), ("Sky Blue", "#7DD3FC"),
        ("Maroon", "#7F1D1D"), ("Red", "#DC2626"), ("Pink", "#F9A8D4"), ("Olive", "#4D7C0F"),
        ("Green", "#16A34A"), ("Mustard", "#CA8A04"), ("Beige", "#E7D8BE"), ("Brown", "#78350F"),
    ];

    private static readonly (string Group, string? Description, (string Name, SizeGroup Sizes)[] Categories)[] Groups =
    [
        ("Menswear", "Clothing for men", [
            ("Shirts", SizeGroup.Alpha), ("T-Shirts", SizeGroup.Alpha), ("Polo Shirts", SizeGroup.Alpha),
            ("Panjabi", SizeGroup.Alpha), ("Trousers", SizeGroup.Waist), ("Jeans", SizeGroup.Waist)]),
        ("Womenswear", "Clothing for women", [
            ("Kurti", SizeGroup.Alpha), ("Salwar Kameez", SizeGroup.Alpha), ("Tops", SizeGroup.Alpha),
            ("Saree", SizeGroup.Free), ("Leggings", SizeGroup.Alpha)]),
        ("Kidswear", "Clothing for children", [
            ("Boys' Shirts", SizeGroup.Kids), ("Girls' Frocks", SizeGroup.Kids), ("Kids' Sets", SizeGroup.Kids)]),
        ("Accessories", "Belts, caps and other accessories", [
            ("Belts", SizeGroup.Waist), ("Caps", SizeGroup.Free), ("Scarves", SizeGroup.Free)]),
    ];

    private static readonly string[] RejectionReasons =
        ["Damaged", "Stained or dirty", "Wrong size", "Wrong colour", "Wrong item", "Poor stitching", "Fabric defect", "Other"];

    private static readonly string[] ExpenseCategories =
        ["Rent", "Electricity and utilities", "Salaries and wages", "Transport and delivery", "Packaging and bags", "Repairs and maintenance", "Tea and refreshments", "Other"];

    /// <summary>Code of the internal payment method that carries a return's refund into an exchange sale.</summary>
    public const string ExchangeCreditCode = GarmentsPOS.Application.Features.Sales.ExchangeService.CreditMethodCode;

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        foreach (var (group, names) in SizeScales)
        {
            var existing = await db.Sizes.IgnoreQueryFilters().Where(s => s.SizeGroup == group).Select(s => s.Name)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < names.Length; i++)
            {
                if (!existing.Contains(names[i], StringComparer.OrdinalIgnoreCase))
                {
                    db.Sizes.Add(new Size { Name = names[i], SizeGroup = group, SortOrder = (i + 1) * 10 });
                }
            }
        }

        var colors = await db.Colors.IgnoreQueryFilters().Select(c => c.Name).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var (name, hex) in Colors.Where(c => !colors.Contains(c.Name, StringComparer.OrdinalIgnoreCase)))
        {
            db.Colors.Add(new Color { Name = name, HexCode = hex });
        }

        var groups = await db.ItemGroups.IgnoreQueryFilters().Include(g => g.Categories)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        for (var i = 0; i < Groups.Length; i++)
        {
            var (groupName, description, categories) = Groups[i];
            var group = groups.FirstOrDefault(g => string.Equals(g.Name, groupName, StringComparison.OrdinalIgnoreCase));
            if (group is null)
            {
                group = new ItemGroup { Name = groupName, Description = description, SortOrder = (i + 1) * 10 };
                db.ItemGroups.Add(group);
            }

            foreach (var (categoryName, sizes) in categories)
            {
                if (!group.Categories.Any(c => string.Equals(c.Name, categoryName, StringComparison.OrdinalIgnoreCase)))
                {
                    group.Categories.Add(new Category { Name = categoryName, SizeGroup = sizes });
                }
            }
        }

        if (!await db.Warehouses.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            db.Warehouses.AddRange(
                new Warehouse { Code = "MAIN", Name = "Main Store", Location = "Shop floor", IsSellable = true, IsDefault = true },
                new Warehouse { Code = "BACK", Name = "Back Store", Location = "Store room", IsSellable = false });
        }

        // Payment methods and tills, only into empty lists (the shop's own changes stay as they are).
        if (!await db.PaymentMethods.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            db.PaymentMethods.AddRange(
                new PaymentMethod { Name = "Cash", Code = "CASH", IsCash = true, SortOrder = 10 },
                new PaymentMethod { Name = "Card", Code = "CARD", RequiresReference = true, SortOrder = 20 },
                new PaymentMethod { Name = "bKash", Code = "BKASH", RequiresReference = true, SortOrder = 30 },
                new PaymentMethod { Name = "Nagad", Code = "NAGAD", RequiresReference = true, SortOrder = 40 },
                new PaymentMethod { Name = "Bank transfer", Code = "BANK", RequiresReference = true, SortOrder = 50 });
        }

        // The system's own exchange-credit method (RET-03) exists in every database, even ones seeded before it.
        if (!await db.PaymentMethods.IgnoreQueryFilters().AnyAsync(m => m.Code == ExchangeCreditCode, cancellationToken).ConfigureAwait(false)
            && !db.PaymentMethods.Local.Any(m => m.Code == ExchangeCreditCode))
        {
            db.PaymentMethods.Add(new PaymentMethod { Name = "Exchange credit", Code = ExchangeCreditCode, IsInternal = true, SortOrder = 900 });
        }

        if (!await db.CashRegisters.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            // Warehouses added above in this same run aren't saved yet; save them first so the tills can point at MAIN.
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            var shopFloor = await db.Warehouses.Where(w => w.IsDefault).Select(w => (int?)w.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (shopFloor is { } warehouseId)
            {
                db.CashRegisters.AddRange(
                    new CashRegister { Name = "Counter 1", WarehouseId = warehouseId },
                    new CashRegister { Name = "Counter 2", WarehouseId = warehouseId });
            }
        }

        // Starter rejection reasons, only into an empty list (reasons the shop renames or deactivates stay as they are).
        if (!await db.RejectionReasons.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            db.RejectionReasons.AddRange(RejectionReasons.Select((name, i) => new RejectionReason { Name = name, SortOrder = (i + 1) * 10 }));
        }

        // Starter expense categories, only into an empty list.
        if (!await db.ExpenseCategories.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            db.ExpenseCategories.AddRange(ExpenseCategories.Select((name, i) => new GarmentsPOS.Domain.Finance.ExpenseCategory { Name = name, SortOrder = (i + 1) * 10 }));
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
