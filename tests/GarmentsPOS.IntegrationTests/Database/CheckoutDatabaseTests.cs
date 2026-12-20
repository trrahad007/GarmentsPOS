using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.IntegrationTests.Database;

/// <summary>
/// POS-07: whole checkouts (invoice, stock, payment in one transaction) racing on real SQL Server. Each task is a
/// different cashier at their own register, so nothing but the stock itself stands between them.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class CheckoutDatabaseTests(SqlServerFixture sqlServer)
{
    private const decimal Price = 500m;
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Parallel_checkouts_never_sell_more_than_is_in_stock()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "checkoutrace", new AmbientUser());
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);
        var (variants, warehouseId) = await CreateVariantsAsync(provider, count: 1, stockEach: 5);
        var tills = await OpenTillsAsync(provider, warehouseId, count: 12);
        var cash = await CashMethodAsync(provider);

        // Twelve cashiers each sell 1 of the last 5 at the same moment.
        var results = await Task.WhenAll(tills.Select(till => CheckoutAsync(provider, till,
            new CheckoutRequest(Guid.NewGuid(), [new CartLine(variants[0], 1)], [new Tender(cash, Price)]))));

        Assert.Equal(5, results.Count(r => r.IsSuccess));
        Assert.All(results.Where(r => r.IsFailure), r => Assert.Equal(CheckoutErrors.Insufficient, r.Errors[0].Code));
        await AssertConsistentAsync(provider, variants, warehouseId, expectedSales: 5);
        await using var scope = provider.CreateAsyncScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<StockService>().GetOnHandAsync(variants[0], warehouseId, _ct));
    }

    [Fact]
    public async Task Multi_item_carts_in_any_order_neither_deadlock_nor_sell_half_a_cart()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "checkoutorder", new AmbientUser());
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);
        var (variants, warehouseId) = await CreateVariantsAsync(provider, count: 3, stockEach: 4);
        var tills = await OpenTillsAsync(provider, warehouseId, count: 10);
        var cash = await CashMethodAsync(provider);

        // Every cart holds all three items, listed in a different order per till (the service locks by variant id),
        // and every other till also takes a second unit of the last item: stock runs out mid-cart for some.
        var results = await Task.WhenAll(tills.Select((till, i) =>
        {
            var order = i % 2 == 0 ? variants : [.. variants.AsEnumerable().Reverse()];
            var lines = order.Select(v => new CartLine(v, v == variants[2] && i % 2 == 1 ? 2 : 1)).ToList();
            return CheckoutAsync(provider, till, new CheckoutRequest(Guid.NewGuid(), lines, [new Tender(cash, Price * lines.Sum(l => l.Quantity))]));
        }));

        var won = results.Count(r => r.IsSuccess);
        Assert.InRange(won, 2, 4); // item 3 (4 units) limits it: 4 single carts at most, 2 double carts at least
        Assert.All(results.Where(r => r.IsFailure), r => Assert.Equal(CheckoutErrors.Insufficient, r.Errors[0].Code));
        await AssertConsistentAsync(provider, variants, warehouseId, expectedSales: won);

        // A refused cart leaves nothing behind: every item went down by exactly the carts that were sold.
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stock = scope.ServiceProvider.GetRequiredService<StockService>();
        Assert.Equal(4 - won, await stock.GetOnHandAsync(variants[0], warehouseId, _ct));
        Assert.Equal(4 - won, await stock.GetOnHandAsync(variants[1], warehouseId, _ct));
        var soldOfThird = await db.SaleLines.Where(l => l.VariantId == variants[2]).SumAsync(l => l.Quantity, _ct);
        Assert.InRange(soldOfThird, 0, 4);
        Assert.Equal(4 - soldOfThird, await stock.GetOnHandAsync(variants[2], warehouseId, _ct));
    }

    [Fact]
    public async Task A_checkout_sent_twice_at_once_makes_one_sale()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "checkoutrepeat", new AmbientUser());
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);
        var (variants, warehouseId) = await CreateVariantsAsync(provider, count: 1, stockEach: 10);
        var till = (await OpenTillsAsync(provider, warehouseId, count: 1))[0];
        var cash = await CashMethodAsync(provider);
        var request = new CheckoutRequest(Guid.NewGuid(), [new CartLine(variants[0], 2)], [new Tender(cash, 1000m)]);

        // A double-tapped "Pay": the same checkout key arrives four times at once.
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CheckoutAsync(provider, till, request)));

        Assert.All(results, r => Assert.True(r.IsSuccess, r.IsFailure ? r.Errors[0].Message : null));
        Assert.Single(results.Select(r => r.Value.SaleId).Distinct());
        Assert.Equal(3, results.Count(r => r.Value.WasRepeat));
        await AssertConsistentAsync(provider, variants, warehouseId, expectedSales: 1);
        await using var scope = provider.CreateAsyncScope();
        Assert.Equal(8, await scope.ServiceProvider.GetRequiredService<StockService>().GetOnHandAsync(variants[0], warehouseId, _ct));
    }

    /// <summary>One cashier's checkout in its own scope, as one HTTP request would be.</summary>
    private async Task<Application.Common.Results.Result<CheckoutResult>> CheckoutAsync(ServiceProvider provider, StaffUser till, CheckoutRequest request)
    {
        await Task.Yield(); // run each till on its own flow, so the user below belongs to this task only
        AmbientUser.Current = till;
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CheckoutService>().CheckoutAsync(request, _ct);
    }

    /// <summary>Ledger matches balances, every sale is fully paid with its lines and stock rows, and nothing was left behind by refused carts.</summary>
    private async Task AssertConsistentAsync(ServiceProvider provider, IReadOnlyList<int> variants, int warehouseId, int expectedSales)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<StockService>().FindMismatchesAsync(_ct));
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<PaymentService>().FindReceiptMismatchesAsync(_ct));

        var sales = await db.Sales.AsNoTracking().Select(s => new { s.Id, s.InvoiceNumber, s.GrandTotal, s.PaidAmount, s.DueAmount, Lines = s.Lines.Count })
            .ToListAsync(_ct);
        Assert.Equal(expectedSales, sales.Count);
        Assert.Equal(expectedSales, sales.Select(s => s.InvoiceNumber).Distinct().Count());
        Assert.All(sales, s => Assert.Equal((s.GrandTotal, 0m), (s.PaidAmount, s.DueAmount)));
        Assert.Equal(expectedSales, await db.Payments.CountAsync(_ct));

        var saleLines = await db.SaleLines.CountAsync(_ct);
        Assert.Equal(saleLines, await db.StockTransactions.CountAsync(t => t.TransactionType == StockTransactionType.Sale && variants.Contains(t.VariantId), _ct));
        foreach (var variant in variants)
        {
            var sold = await db.SaleLines.Where(l => l.VariantId == variant).SumAsync(l => (int?)l.Quantity, _ct) ?? 0;
            var moved = await db.StockTransactions.Where(t => t.VariantId == variant && t.WarehouseId == warehouseId && t.TransactionType == StockTransactionType.Sale)
                .SumAsync(t => (int?)t.QuantityChange, _ct) ?? 0;
            Assert.Equal(-sold, moved);
        }
    }

    private async Task<int> CashMethodAsync(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().PaymentMethods.Where(m => m.Code == "CASH").Select(m => m.Id).SingleAsync(_ct);
    }

    /// <summary>Products priced at ৳500 with opening stock in the main warehouse.</summary>
    private async Task<(IReadOnlyList<int> Variants, int WarehouseId)> CreateVariantsAsync(ServiceProvider provider, int count, int stockEach)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = await db.Categories.FirstAsync(c => c.SizeGroup == SizeGroup.Alpha, _ct);
        var size = await db.Sizes.FirstAsync(s => s.Name == "M", _ct);
        var color = await db.Colors.FirstAsync(c => c.Name == "Navy", _ct);
        var warehouse = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        var products = Enumerable.Range(0, count).Select(_ =>
        {
            var code = "C" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
            var product = new Product { Name = "Race tee " + code, StyleCode = code, CategoryId = category.Id, DefaultSellingPrice = Price };
            product.Variants.Add(new ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = code + "-NVY-M", SellingPrice = Price, AverageCost = 300m });
            return product;
        }).ToList();
        db.Products.AddRange(products);
        await db.SaveChangesAsync(_ct);

        var stock = scope.ServiceProvider.GetRequiredService<StockService>();
        await using var transaction = await db.Database.BeginTransactionAsync(_ct);
        foreach (var variant in products.Select(p => p.Variants[0].Id).Order())
        {
            Assert.True((await stock.IncreaseAsync(new StockMovement(variant, warehouse, stockEach, StockTransactionType.OpeningBalance, StockSourceType.OpeningBalance, UnitCost: 300m), _ct)).IsSuccess);
        }

        await transaction.CommitAsync(_ct);
        return (products.Select(p => p.Variants[0].Id).ToList(), warehouse);
    }

    /// <summary>One cashier per till: an employee, a register in the warehouse, and an open session.</summary>
    private async Task<IReadOnlyList<StaffUser>> OpenTillsAsync(ServiceProvider provider, int warehouseId, int count)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var permissions = RolePermissionMap.For(Roles.SalesEmployee).ToHashSet(StringComparer.Ordinal);
        var tills = new List<StaffUser>();
        for (var i = 0; i < count; i++)
        {
            var employee = new Employee { EmployeeCode = $"EMP-T{i:00}", FullName = $"Cashier {i}", Designation = "Sales" };
            var register = new CashRegister { Name = $"Race till {i}", WarehouseId = warehouseId };
            db.Employees.Add(employee);
            db.CashRegisters.Add(register);
            await db.SaveChangesAsync(_ct);
            db.CashRegisterSessions.Add(new CashRegisterSession
            {
                CashRegisterId = register.Id, OpenedByEmployeeId = employee.Id, OpenedAt = SqlServerServices.Now,
                BusinessDate = DateOnly.FromDateTime(SqlServerServices.Now), OpeningFloat = 1000m,
            });
            await db.SaveChangesAsync(_ct);
            tills.Add(new StaffUser($"till-{i}", employee.Id, permissions));
        }

        return tills;
    }
}
