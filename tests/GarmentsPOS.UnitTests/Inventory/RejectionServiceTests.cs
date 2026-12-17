using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Inventory;

/// <summary>The rejections register (INV-04): writing off and restocking rejected goods in parts.</summary>
public sealed class RejectionServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _tee;   // 10 in stock at ৳300 average cost
    private int _main;
    private int _reason;
    private int _receipts = 6;

    public async ValueTask InitializeAsync()
    {
        await _host.RoleSeeder.SeedAsync();
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit, Permissions.Inventory.OpeningBalance]);
        var category = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        var m = await _host.Db.Sizes.Where(s => s.Name == "M").Select(s => s.Id).ToListAsync(_ct);
        var navy = await _host.Db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).ToListAsync(_ct);
        var tee = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Tee", StyleCode = "TEE-1", CategoryId = category, DefaultSellingPrice = 500m }, _ct)).Value;
        await _host.Products.GenerateVariantsAsync(tee, new GenerateVariantsInput { SizeIds = m, ColorIds = navy }, _ct);
        _tee = await _host.Db.ProductVariants.Where(v => v.ProductId == tee).Select(v => v.Id).SingleAsync(_ct);
        _main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        Assert.True((await _host.Scope.ServiceProvider.GetRequiredService<OpeningStockService>()
            .PostAsync(new OpeningStockInput(_main, [new(_tee, 10, 300m)]), _ct)).IsSuccess);
        _reason = await _host.Db.RejectionReasons.OrderBy(r => r.SortOrder).Select(r => r.Id).FirstAsync(_ct);
        ActAs(Roles.InventoryOfficer);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private RejectionService Rejections => _host.Scope.ServiceProvider.GetRequiredService<RejectionService>();

    private void ActAs(string role)
    {
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(role));
    }

    /// <summary>Goods refused at receiving on a real goods receipt from Dhaka Fabrics.</summary>
    private async Task<int> RefusedAtReceivingAsync(int quantity)
    {
        var supplier = new Supplier { SupplierCode = "SUP-" + Guid.NewGuid().ToString("N")[..4], SupplierName = "Dhaka Fabrics" };
        _host.Db.Suppliers.Add(supplier);
        await _host.Db.SaveChangesAsync(_ct);
        var order = new PurchaseOrder { PoNumber = "PO-T-" + Guid.NewGuid().ToString("N")[..6], SupplierId = supplier.Id, WarehouseId = _main, OrderDate = new DateOnly(2026, 12, 10), Status = PurchaseOrderStatus.Received };
        _host.Db.PurchaseOrders.Add(order);
        await _host.Db.SaveChangesAsync(_ct);
        var receipt = new GoodsReceipt { GrnNumber = "GRN-2026-00000" + (++_receipts), PurchaseOrderId = order.Id, SupplierId = supplier.Id, WarehouseId = _main, ReceivedAt = _host.Clock.UtcNow, ReceivedOn = new DateOnly(2026, 12, 11) };
        _host.Db.GoodsReceipts.Add(receipt);
        await _host.Db.SaveChangesAsync(_ct);
        var rejection = new Rejection
        {
            VariantId = _tee, WarehouseId = _main, SourceType = RejectionSource.GoodsReceipt, SourceId = receipt.Id, Quantity = quantity,
            RejectionReasonId = _reason, RejectedAt = _host.Clock.UtcNow, Notes = "Stitching loose",
        };
        _host.Db.Rejections.Add(rejection);
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.ChangeTracker.Clear();
        return rejection.Id;
    }

    private Task<Guid> VersionAsync(int id) => _host.Db.Rejections.Where(r => r.Id == id).Select(r => r.Version).SingleAsync(_ct);

    private Task<int> OnHandAsync() => _host.Db.StockBalances.AsNoTracking().Where(b => b.VariantId == _tee).Select(b => b.QuantityOnHand).SingleAsync(_ct);

    [Fact]
    public async Task Rejections_are_written_off_in_parts_until_none_are_left()
    {
        var id = await RefusedAtReceivingAsync(5);

        Assert.True((await Rejections.ScrapAsync(id, await VersionAsync(id), 2, "Torn, thrown away", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        var partly = await Rejections.GetAsync(id, _ct);
        Assert.Equal((3, RejectionDisposition.Pending), (partly!.Rejection.Outstanding, partly.Rejection.Disposition));
        Assert.Equal((RejectionDisposition.Scrapped, 2, 600m), (partly.Resolutions.Single().Disposition, partly.Resolutions.Single().Quantity, partly.Resolutions.Single().Value));

        Assert.Equal("rejection.quantity", (await Rejections.ScrapAsync(id, await VersionAsync(id), 4, "Too many", _ct)).Errors[0].Code);
        Assert.Equal("rejection.notes", (await Rejections.ScrapAsync(id, await VersionAsync(id), 1, " ", _ct)).Errors[0].Code);
        Assert.Equal("rejection.changed", (await Rejections.ScrapAsync(id, Guid.NewGuid(), 1, "Stale page", _ct)).Errors[0].Code);
        _host.Db.ChangeTracker.Clear();
        Assert.True((await Rejections.ScrapAsync(id, await VersionAsync(id), 3, "Rest thrown away", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var done = await Rejections.GetAsync(id, _ct);
        Assert.Equal((0, RejectionDisposition.Scrapped, false), (done!.Rejection.Outstanding, done.Rejection.Disposition, done.CanScrap));
        Assert.Equal(10, await OnHandAsync()); // written off: stock never changes
    }

    [Fact]
    public async Task Only_managers_put_repaired_goods_back_into_stock_at_the_average_cost()
    {
        var id = await RefusedAtReceivingAsync(4);

        Assert.Equal(RejectionErrors.Forbidden, (await Rejections.RestockAsync(id, await VersionAsync(id), 2, "Resewn", _ct)).Errors[0].Code);
        Assert.False((await Rejections.GetAsync(id, _ct))!.CanRestock);

        ActAs(Roles.Manager);
        Assert.True((await Rejections.RestockAsync(id, await VersionAsync(id), 2, "Resewn the seams", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        Assert.Equal(12, await OnHandAsync());
        var ledger = await _host.Db.StockTransactions.AsNoTracking().SingleAsync(t => t.TransactionType == StockTransactionType.RejectionRestock, _ct);
        Assert.Equal((2, (int?)id, StockSourceType.Rejection), (ledger.QuantityChange, ledger.SourceId, ledger.SourceType));
        Assert.Equal(300m, await _host.Db.ProductVariants.Where(v => v.Id == _tee).Select(v => v.AverageCost).SingleAsync(_ct));
        Assert.Equal(2, (await Rejections.GetAsync(id, _ct))!.Rejection.Outstanding);

        // The rest written off: a mixed outcome keeps no single disposition.
        Assert.True((await Rejections.ScrapAsync(id, await VersionAsync(id), 2, "Could not be fixed", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        var done = await Rejections.GetAsync(id, _ct);
        Assert.Equal((0, RejectionDisposition.Pending), (done!.Rejection.Outstanding, done.Rejection.Disposition));
        Assert.Equal([RejectionDisposition.RepairedAndRestocked, RejectionDisposition.Scrapped], done.Resolutions.Select(r => r.Disposition));

        ActAs(Roles.Admin); // restock only
        Assert.Equal(RejectionErrors.Forbidden, (await Rejections.ScrapAsync(id, await VersionAsync(id), 1, "Thrown away", _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task The_register_shows_where_goods_came_from_and_filters_by_status()
    {
        var waiting = await RefusedAtReceivingAsync(3);
        var resolved = await RefusedAtReceivingAsync(1);
        Assert.True((await Rejections.ScrapAsync(resolved, await VersionAsync(resolved), 1, "Thrown away", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var pending = await Rejections.ListAsync(new RejectionQuery(), _ct);
        var row = Assert.Single(pending.Items);
        Assert.Equal((waiting, "GRN-2026-000007", "Dhaka Fabrics", RejectionSource.GoodsReceipt), (row.Id, row.SourceNumber, row.SupplierName, row.Source));
        Assert.Equal([resolved], (await Rejections.ListAsync(new RejectionQuery(RejectionFilter.Resolved), _ct)).Items.Select(r => r.Id));
        Assert.Equal(2, (await Rejections.ListAsync(new RejectionQuery(RejectionFilter.All, Search: "TEE-1"), _ct)).TotalCount);
        Assert.Equal(0, (await Rejections.ListAsync(new RejectionQuery(RejectionFilter.All, RejectionSource.SalesReturn), _ct)).TotalCount);
        Assert.Null(await Rejections.GetAsync(999, _ct));
    }
}
