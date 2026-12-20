using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Sales;

public sealed record HoldLine(int VariantId, int Quantity, decimal LineDiscount = 0m);

public sealed record HoldRequest(IReadOnlyList<HoldLine> Lines, Discount? InvoiceDiscount, int? CustomerId, string? Label);

public sealed record HeldSaleRow(int Id, string? Label, string? CustomerName, int Items, DateTime HeldAtLocal);

/// <summary>A held line ready for the POS cart: what the cashier sees, with today's price and stock in their warehouse.</summary>
public sealed record HeldCartLine(int VariantId, string Sku, string ProductName, string ColorName, string SizeName, decimal Price, int Available, int Quantity, decimal LineDiscount);

public sealed record HeldCart(IReadOnlyList<HeldCartLine> Lines, Discount? InvoiceDiscount, CustomerLookup? Customer, IReadOnlyList<string> Notices);

/// <summary>
/// Held (parked) sales at the POS (POS-08): a cashier parks a cart and resumes it later. Each cashier sees only their
/// own carts; nothing is reserved and nothing is priced here, so checkout re-validates and re-prices everything.
/// Items no longer sold, and customers no longer active, are dropped on resume with a notice.
/// </summary>
public sealed class HeldSaleService(IApplicationDbContext db, ICurrentUser currentUser, IClock clock, IBusinessCalendar calendar)
{
    public const int MaxHeldPerCashier = 20;
    public const int MaxLines = 100;

    public async Task<Result<int>> HoldAsync(HoldRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!currentUser.HasPermission(Permissions.Sales.Pos) || currentUser.EmployeeId is not { } employeeId)
        {
            return Result<int>.Fail("held.forbidden", "Only cashiers can hold sales.");
        }

        var lines = request.Lines.Where(l => l.Quantity > 0).ToList();
        if (lines.Count == 0 || lines.Count > MaxLines || lines.GroupBy(l => l.VariantId).Any(g => g.Count() > 1) || lines.Any(l => l.LineDiscount < 0m))
        {
            return Result<int>.Fail("held.lines", "Add at least one item before holding the sale.");
        }

        var label = string.IsNullOrWhiteSpace(request.Label) ? null : request.Label.Trim();
        if (label is { Length: > HeldSale.LabelLength })
        {
            return Result<int>.Fail("held.label", $"Use {HeldSale.LabelLength} characters or fewer for the note.");
        }

        if (await db.HeldSales.CountAsync(h => h.EmployeeId == employeeId, cancellationToken).ConfigureAwait(false) >= MaxHeldPerCashier)
        {
            return Result<int>.Fail("held.too_many", $"You already have {MaxHeldPerCashier} sales on hold. Finish or discard one first.");
        }

        var ids = lines.Select(l => l.VariantId).ToList();
        if (await db.ProductVariants.CountAsync(v => ids.Contains(v.Id), cancellationToken).ConfigureAwait(false) != ids.Count)
        {
            return Result<int>.Fail("held.item", "Some items no longer exist. Remove them from the cart.");
        }

        if (request.CustomerId is { } customerId && !await db.Customers.AnyAsync(c => c.Id == customerId, cancellationToken).ConfigureAwait(false))
        {
            return Result<int>.Fail("held.customer", "That customer no longer exists.");
        }

        var held = new HeldSale
        {
            EmployeeId = employeeId,
            CustomerId = request.CustomerId,
            Label = label,
            InvoiceDiscountKind = request.InvoiceDiscount is { Value: > 0m } d ? d.Kind.ToString() : null,
            InvoiceDiscountValue = request.InvoiceDiscount is { Value: > 0m } v ? v.Value : 0m,
            HeldAt = clock.UtcNow,
        };
        held.Lines.AddRange(lines.Select(l => new HeldSaleLine { VariantId = l.VariantId, Quantity = l.Quantity, LineDiscount = l.LineDiscount }));
        db.HeldSales.Add(held);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(held.Id);
    }

    public async Task<IReadOnlyList<HeldSaleRow>> ListMineAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId is not { } employeeId)
        {
            return [];
        }

        var rows = await db.HeldSales.AsNoTracking().Where(h => h.EmployeeId == employeeId).OrderBy(h => h.HeldAt)
            .Select(h => new { h.Id, h.Label, Customer = h.Customer == null ? null : h.Customer.FullName, Items = h.Lines.Sum(l => l.Quantity), h.HeldAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(r => new HeldSaleRow(r.Id, r.Label, r.Customer, r.Items, calendar.ToLocalTime(r.HeldAt))).ToList();
    }

    /// <summary>Loads one of the cashier's held carts for the POS (priced and stocked for <paramref name="warehouseId"/>) and removes it.</summary>
    public async Task<HeldCart?> ResumeAsync(int id, int warehouseId, CancellationToken cancellationToken = default)
    {
        var held = await LoadMineAsync(id, cancellationToken).ConfigureAwait(false);
        if (held is null)
        {
            return null;
        }

        var ids = held.Lines.Select(l => l.VariantId).ToList();
        var variants = await db.ProductVariants.AsNoTracking().IgnoreQueryFilters().Where(v => ids.Contains(v.Id))
            .Select(v => new
            {
                v.Id, v.Sku, ProductName = v.Product!.Name, ColorName = v.Color!.Name, SizeName = v.Size!.Name, v.SellingPrice,
                Sellable = v.IsActive && v.Product.IsActive && !v.IsDeleted && !v.Product.IsDeleted,
                Available = db.StockBalances.Where(b => b.VariantId == v.Id && b.WarehouseId == warehouseId).Select(b => (int?)b.QuantityOnHand).FirstOrDefault() ?? 0,
            })
            .ToDictionaryAsync(v => v.Id, cancellationToken).ConfigureAwait(false);
        var notices = new List<string>();
        var lines = new List<HeldCartLine>();
        foreach (var line in held.Lines.OrderBy(l => l.Id))
        {
            if (!variants.TryGetValue(line.VariantId, out var v) || !v.Sellable)
            {
                notices.Add($"{(v is null ? "An item" : v.Sku)} is no longer sold and was left out.");
                continue;
            }

            lines.Add(new HeldCartLine(v.Id, v.Sku, v.ProductName, v.ColorName, v.SizeName, v.SellingPrice, v.Available, line.Quantity, line.LineDiscount));
        }

        CustomerLookup? customer = null;
        if (held.CustomerId is { } customerId)
        {
            customer = await db.Customers.AsNoTracking().Where(c => c.Id == customerId && c.IsActive)
                .Select(c => new CustomerLookup(c.Id, c.CustomerCode, c.FullName, c.Phone, c.CreditLimit)).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (customer is null)
            {
                notices.Add("The customer is no longer active, so the sale is back to walk-in.");
            }
        }

        Discount? invoiceDiscount = held.InvoiceDiscountKind is { } kind && Enum.TryParse<DiscountKind>(kind, out var parsed) && held.InvoiceDiscountValue > 0m
            ? new Discount(parsed, held.InvoiceDiscountValue)
            : null;
        db.HeldSales.Remove(held);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new HeldCart(lines, invoiceDiscount, customer, notices);
    }

    public async Task<bool> DiscardAsync(int id, CancellationToken cancellationToken = default)
    {
        var held = await LoadMineAsync(id, cancellationToken).ConfigureAwait(false);
        if (held is null)
        {
            return false;
        }

        db.HeldSales.Remove(held);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Only the current cashier's own held cart; anyone else's behaves as missing.</summary>
    private async Task<HeldSale?> LoadMineAsync(int id, CancellationToken cancellationToken) =>
        currentUser.EmployeeId is not { } employeeId || !currentUser.HasPermission(Permissions.Sales.Pos)
            ? null
            : await db.HeldSales.Include(h => h.Lines).SingleOrDefaultAsync(h => h.Id == id && h.EmployeeId == employeeId, cancellationToken).ConfigureAwait(false);
}
