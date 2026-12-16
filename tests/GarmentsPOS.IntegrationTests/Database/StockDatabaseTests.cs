using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.IntegrationTests.Database;

/// <summary>Stock rules on real SQL Server, where concurrent tills actually run in parallel.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class StockDatabaseTests(SqlServerFixture sqlServer)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Parallel_tills_can_never_sell_more_than_is_in_stock()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "stockrace");
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);
        var (variantId, warehouseId) = await CreateVariantAsync(provider);
        await MoveAsync(provider, s => s.IncreaseAsync(Opening(variantId, warehouseId, 5), _ct));

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => MoveAsync(provider,
            s => s.DecreaseAsync(new StockMovement(variantId, warehouseId, 1, StockTransactionType.Sale, StockSourceType.Sale), _ct))));

        Assert.Equal(5, results.Count(r => r.IsSuccess));
        Assert.All(results.Where(r => r.IsFailure), r => Assert.Equal(StockErrors.Insufficient, r.Errors[0].Code));

        await using var scope = provider.CreateAsyncScope();
        var stock = scope.ServiceProvider.GetRequiredService<StockService>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(0, await stock.GetOnHandAsync(variantId, warehouseId, _ct));
        Assert.Equal(6, await db.StockTransactions.CountAsync(t => t.VariantId == variantId, _ct));
        Assert.Equal([0, 1, 2, 3, 4], results.Where(r => r.IsSuccess).Select(r => r.Value.BalanceAfter).Order());
        Assert.Empty(await stock.FindMismatchesAsync(_ct));
    }

    [Fact]
    public async Task Parallel_first_receipts_into_a_new_warehouse_share_one_balance_row()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "stockcreate");
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);
        var (variantId, warehouseId) = await CreateVariantAsync(provider);

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            MoveAsync(provider, s => s.IncreaseAsync(Opening(variantId, warehouseId, 2), _ct))));

        Assert.All(results, r => Assert.True(r.IsSuccess));
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var balance = await db.StockBalances.AsNoTracking().SingleAsync(b => b.VariantId == variantId && b.WarehouseId == warehouseId, _ct);
        Assert.Equal(20, balance.QuantityOnHand);
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<StockService>().FindMismatchesAsync(_ct));
    }

    [Fact]
    public async Task Stock_views_run_on_SQL_Server_and_agree_with_the_ledger()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "stockviews");
        await provider.InitializeDatabaseAsync("GarmentsDev2026", _ct); // demo catalog with opening stock
        await using var scope = provider.CreateAsyncScope();
        var queries = scope.ServiceProvider.GetRequiredService<StockQueryService>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var units = await db.StockBalances.SumAsync(b => b.QuantityOnHand, _ct);
        var main = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);

        var summary = await queries.GetSummaryAsync(_ct);
        var products = await queries.ListProductsAsync(new StockProductQuery(PageSize: 100), _ct);
        var lowOnly = await queries.ListProductsAsync(new StockProductQuery(WarehouseId: main, LowOnly: true, PageSize: 100), _ct);
        var low = await queries.ListLowStockAsync(new LowStockQuery(PageSize: 100), _ct);
        var today = scope.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Common.Time.IBusinessCalendar>().Today;
        var movements = await queries.ListMovementsAsync(new MovementQuery(Search: "SHR", From: today, To: today), _ct);
        var product = await queries.GetProductAsync(products.Items[0].ProductId, _ct);

        Assert.Equal(units, summary.UnitsOnHand);
        Assert.Equal(units, products.Items.Sum(p => p.OnHand));
        Assert.True(summary.Value > 0);
        Assert.Equal(summary.LowCount + summary.OutCount, low.TotalCount);
        Assert.NotEmpty(lowOnly.Items);
        Assert.NotEmpty(movements.Items);
        Assert.All(movements.Items, m => Assert.Contains("SHR", m.Sku, StringComparison.Ordinal));
        Assert.Equal(products.Items[0].OnHand, product!.Variants.Sum(v => v.Total));
    }

    [Fact]
    public async Task Purchase_order_drafts_save_edit_and_submit_on_SQL_Server()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "purchaseorders");
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);
        var (variantId, warehouseId) = await CreateVariantAsync(provider);
        int supplierId, orderId;
        await using (var scope = provider.CreateAsyncScope())
        {
            var suppliers = scope.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Features.People.SupplierService>();
            supplierId = (await suppliers.SaveAsync(null, new() { Name = "SQL supplier", PaymentTermsDays = 30 }, _ct)).Value;
            var orders = scope.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Features.Purchasing.PurchaseOrderService>();
            var created = await orders.SaveDraftAsync(null, new() { SupplierId = supplierId, WarehouseId = warehouseId, Lines = [new(variantId, 10, 99.5m)] }, _ct);
            Assert.True(created.IsSuccess);
            orderId = created.Value;
        }

        await using (var scope = provider.CreateAsyncScope())
        {
            var orders = scope.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Features.Purchasing.PurchaseOrderService>();
            var edit = (await orders.GetForEditAsync(orderId, _ct))!;
            Assert.True((await orders.SaveDraftAsync(orderId, edit with { Lines = [new(variantId, 4, 120m)] }, _ct)).IsSuccess); // same variant, replaced line
        }

        await using (var scope = provider.CreateAsyncScope())
        {
            var orders = scope.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Features.Purchasing.PurchaseOrderService>();
            var order = (await orders.GetAsync(orderId, _ct))!;
            Assert.Equal((480m, 4), (order.TotalAmount, order.Units));
            Assert.True((await orders.SubmitAsync(orderId, order.Version, _ct)).IsSuccess);
            Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().StockTransactions.AnyAsync(_ct));
        }
    }

    [Fact]
    public async Task Two_people_receiving_the_same_order_at_once_cannot_both_post()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "receiverace");
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);
        var (variantId, warehouseId) = await CreateVariantAsync(provider);
        int orderId, lineId;
        Guid version;
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var supplier = new GarmentsPOS.Domain.People.Supplier { SupplierCode = "SUP-9001", SupplierName = "Race supplier" };
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync(_ct);
            var order = new GarmentsPOS.Domain.Purchasing.PurchaseOrder
            {
                PoNumber = "PO-RACE-1", SupplierId = supplier.Id, WarehouseId = warehouseId, OrderDate = new DateOnly(2026, 12, 16),
                Status = GarmentsPOS.Domain.Purchasing.PurchaseOrderStatus.Approved, ApprovedAt = DateTime.UtcNow, Subtotal = 1000m, TotalAmount = 1000m,
            };
            order.Lines.Add(new GarmentsPOS.Domain.Purchasing.PurchaseOrderLine { VariantId = variantId, QuantityOrdered = 10, UnitCost = 100m });
            db.PurchaseOrders.Add(order);
            await db.SaveChangesAsync(_ct);
            (orderId, lineId, version) = (order.Id, order.Lines[0].Id, order.Version);
        }

        // Five people post 4 units each against the same version of the order: at most one may win.
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 5).Select(async _ =>
        {
            await using var scope = provider.CreateAsyncScope();
            var receipts = scope.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Features.Purchasing.GoodsReceiptService>();
            try
            {
                var result = await receipts.PostAsync(orderId, new() { Version = version, Lines = [new(lineId, 4, 0)] }, _ct);
                return result.IsSuccess;
            }
            catch (DbUpdateConcurrencyException)
            {
                return false;
            }
        }));

        Assert.Equal(1, outcomes.Count(won => won));
        await using var check = provider.CreateAsyncScope();
        var checkDb = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await checkDb.GoodsReceipts.CountAsync(g => g.PurchaseOrderId == orderId, _ct));
        Assert.Equal(4, await checkDb.PurchaseOrderLines.Where(l => l.Id == lineId).Select(l => l.QuantityReceived).SingleAsync(_ct));
        Assert.Equal(4, await check.ServiceProvider.GetRequiredService<StockService>().GetOnHandAsync(variantId, warehouseId, _ct));
        Assert.Empty(await check.ServiceProvider.GetRequiredService<StockService>().FindMismatchesAsync(_ct));
    }

    [Fact]
    public async Task SQL_Server_allows_one_open_register_session_per_register_and_per_employee()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "registers");
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var registers = await db.CashRegisters.OrderBy(r => r.Name).Select(r => r.Id).ToListAsync(_ct);
        Assert.Equal(2, registers.Count); // seeded in every environment
        var a = new GarmentsPOS.Domain.People.Employee { EmployeeCode = "EMP-R1", FullName = "Till One", Designation = "Sales" };
        var b = new GarmentsPOS.Domain.People.Employee { EmployeeCode = "EMP-R2", FullName = "Till Two", Designation = "Sales" };
        db.Employees.AddRange(a, b);
        await db.SaveChangesAsync(_ct);
        GarmentsPOS.Domain.Sales.CashRegisterSession Session(int register, int employee) =>
            new() { CashRegisterId = register, OpenedByEmployeeId = employee, OpenedAt = DateTime.UtcNow, OpeningFloat = 100m };

        db.CashRegisterSessions.Add(Session(registers[0], a.Id));
        await db.SaveChangesAsync(_ct);

        db.CashRegisterSessions.Add(Session(registers[0], b.Id)); // same register
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(_ct));
        db.ChangeTracker.Clear();
        db.CashRegisterSessions.Add(Session(registers[1], a.Id)); // same employee
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(_ct));
        db.ChangeTracker.Clear();

        // Closed sessions don't count: after closing, the register and the employee are free again.
        var open = await db.CashRegisterSessions.SingleAsync(_ct);
        open.Status = GarmentsPOS.Domain.Sales.CashRegisterSessionStatus.Closed;
        (open.ClosedAt, open.ExpectedCash, open.CountedCash, open.Variance) = (DateTime.UtcNow, 100m, 100m, 0m);
        await db.SaveChangesAsync(_ct);
        db.CashRegisterSessions.AddRange(Session(registers[0], b.Id), Session(registers[1], a.Id));
        await db.SaveChangesAsync(_ct);
        Assert.Equal(2, await db.CashRegisterSessions.CountAsync(s => s.Status == GarmentsPOS.Domain.Sales.CashRegisterSessionStatus.Open, _ct));
    }

    [Fact]
    public async Task Parallel_payments_can_never_overpay_a_goods_receipt()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "paymentrace");
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);
        var (variantId, warehouseId) = await CreateVariantAsync(provider);
        int supplierId, receiptId, cash;
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var supplier = new GarmentsPOS.Domain.People.Supplier { SupplierCode = "SUP-9100", SupplierName = "Pay race supplier" };
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync(_ct);
            var order = new GarmentsPOS.Domain.Purchasing.PurchaseOrder
            {
                PoNumber = "PO-PAY-1", SupplierId = supplier.Id, WarehouseId = warehouseId, OrderDate = new DateOnly(2026, 12, 16),
                Status = GarmentsPOS.Domain.Purchasing.PurchaseOrderStatus.Received, ApprovedAt = DateTime.UtcNow,
            };
            db.PurchaseOrders.Add(order);
            await db.SaveChangesAsync(_ct);
            var receipt = new GarmentsPOS.Domain.Purchasing.GoodsReceipt
            {
                GrnNumber = "GRN-PAY-1", PurchaseOrderId = order.Id, SupplierId = supplier.Id, WarehouseId = warehouseId,
                ReceivedAt = DateTime.UtcNow, ReceivedOn = new DateOnly(2026, 12, 16), AcceptedTotal = 1000m,
            };
            db.GoodsReceipts.Add(receipt);
            await db.SaveChangesAsync(_ct);
            (supplierId, receiptId) = (supplier.Id, receipt.Id);
            cash = await db.PaymentMethods.Where(m => m.Code == "CASH").Select(m => m.Id).SingleAsync(_ct);
        }

        // Eight people pay ৳300 at once against a ৳1,000 receipt: at most three can succeed.
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var scope = provider.CreateAsyncScope();
            var payments = scope.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Features.Finance.PaymentService>();
            try
            {
                return (await payments.PostAsync(new(GarmentsPOS.Domain.Finance.PaymentDirection.Outbound, cash, 300m,
                    [new(GarmentsPOS.Application.Features.Finance.AllocationTarget.GoodsReceipt, receiptId, 300m)], SupplierId: supplierId), _ct)).IsSuccess;
            }
            catch (DbUpdateConcurrencyException)
            {
                return false;
            }
        }));

        var won = outcomes.Count(o => o);
        Assert.InRange(won, 1, 3);
        await using var check = provider.CreateAsyncScope();
        var paymentsCheck = check.ServiceProvider.GetRequiredService<GarmentsPOS.Application.Features.Finance.PaymentService>();
        Assert.Equal(1000m - (300m * won), await paymentsCheck.ReceiptOutstandingAsync(receiptId, _ct));
        Assert.Empty(await paymentsCheck.FindReceiptMismatchesAsync(_ct));
        Assert.Equal(won, await check.ServiceProvider.GetRequiredService<AppDbContext>().Payments.CountAsync(_ct));
    }

    private static StockMovement Opening(int variantId, int warehouseId, int quantity) =>
        new(variantId, warehouseId, quantity, StockTransactionType.OpeningBalance, StockSourceType.OpeningBalance);

    /// <summary>One "document": its own scope and transaction, committed only on success.</summary>
    private static async Task<Application.Common.Results.Result<StockMovementResult>> MoveAsync(
        ServiceProvider provider, Func<StockService, Task<Application.Common.Results.Result<StockMovementResult>>> move)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = await move(scope.ServiceProvider.GetRequiredService<StockService>());
        if (result.IsSuccess)
        {
            await transaction.CommitAsync();
        }

        return result;
    }

    private async Task<(int VariantId, int WarehouseId)> CreateVariantAsync(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = await db.Categories.FirstAsync(c => c.SizeGroup == SizeGroup.Alpha, _ct);
        var size = await db.Sizes.FirstAsync(s => s.Name == "M", _ct);
        var color = await db.Colors.FirstAsync(c => c.Name == "Navy", _ct);
        var code = "R" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var product = new Product { Name = "Race tee", StyleCode = code, CategoryId = category.Id };
        product.Variants.Add(new ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = code + "-NVY-M" });
        db.Products.Add(product);
        await db.SaveChangesAsync(_ct);
        var warehouse = await db.Warehouses.SingleAsync(w => w.IsDefault, _ct);
        return (product.Variants[0].Id, warehouse.Id);
    }
}
