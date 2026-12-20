using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Inventory;

/// <summary>Stock transfers (INV-06): both sides or nothing, average cost untouched, moved back once.</summary>
public sealed class StockTransferServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _main;
    private int _back;
    private List<(int Id, string Sku)> _items = [];

    public async ValueTask InitializeAsync()
    {
        await _host.RoleSeeder.SeedAsync();
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit, Permissions.Inventory.OpeningBalance]);
        var category = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        var sizes = await _host.Db.Sizes.Where(s => s.Name == "M" || s.Name == "L").Select(s => s.Id).ToListAsync(_ct);
        var navy = await _host.Db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).ToListAsync(_ct);
        var tee = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Tee", StyleCode = "TEE-1", CategoryId = category, DefaultSellingPrice = 500m }, _ct)).Value;
        await _host.Products.GenerateVariantsAsync(tee, new GenerateVariantsInput { SizeIds = sizes, ColorIds = navy }, _ct);
        _items = (await _host.Db.ProductVariants.Where(v => v.ProductId == tee).OrderBy(v => v.Id).Select(v => new { v.Id, v.Sku }).ToListAsync(_ct))
            .Select(v => (v.Id, v.Sku)).ToList();
        _main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        _back = await _host.Db.Warehouses.Where(w => !w.IsDefault).Select(w => w.Id).FirstAsync(_ct);
        Assert.True((await _host.Scope.ServiceProvider.GetRequiredService<OpeningStockService>()
            .PostAsync(new OpeningStockInput(_back, [new(_items[0].Id, 10, 300m), new(_items[1].Id, 2, 320m)]), _ct)).IsSuccess);
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(Roles.InventoryOfficer));
        _host.User.UserId = "officer-1";
        _host.Db.ChangeTracker.Clear();
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private StockTransferService Transfers => _host.Scope.ServiceProvider.GetRequiredService<StockTransferService>();

    private Task<int> OnHandAsync(int variant, int warehouse) =>
        _host.Scope.ServiceProvider.GetRequiredService<StockService>().GetOnHandAsync(variant, warehouse, _ct);

    [Fact]
    public async Task A_transfer_moves_every_line_out_of_one_warehouse_and_into_the_other()
    {
        var averageBefore = await _host.Db.ProductVariants.Where(v => v.Id == _items[0].Id).Select(v => v.AverageCost).SingleAsync(_ct);
        var created = await Transfers.CreateAsync(new StockTransferRequest(_back, _main, [new(_items[0].Sku.ToLowerInvariant(), 4), new(_items[1].Sku, 2), new("", 0)], "Restock the shelf"), _ct);
        Assert.True(created.IsSuccess, created.IsFailure ? created.Errors[0].Message : null);
        _host.Db.ChangeTracker.Clear();

        Assert.Equal((6, 4), (await OnHandAsync(_items[0].Id, _back), await OnHandAsync(_items[0].Id, _main)));
        Assert.Equal((0, 2), (await OnHandAsync(_items[1].Id, _back), await OnHandAsync(_items[1].Id, _main)));
        var moves = await _host.Db.StockTransactions.AsNoTracking().Where(t => t.SourceType == StockSourceType.StockTransfer).ToListAsync(_ct);
        Assert.Equal(4, moves.Count);
        Assert.Equal(0, moves.Sum(m => m.QuantityChange));
        Assert.All(moves, m => Assert.Equal(created.Value, m.SourceId));
        Assert.Equal(averageBefore, await _host.Db.ProductVariants.Where(v => v.Id == _items[0].Id).Select(v => v.AverageCost).SingleAsync(_ct));

        var details = (await Transfers.GetAsync(created.Value, _ct))!;
        Assert.StartsWith("TRF-", details.TransferNumber, StringComparison.Ordinal);
        Assert.Equal((6, 1840m, true), (details.Units, details.Value, details.CanReverse)); // 4 × 300 + 2 × 320
        Assert.Empty(await _host.Scope.ServiceProvider.GetRequiredService<StockService>().FindMismatchesAsync(_ct));
    }

    [Fact]
    public async Task Nothing_moves_when_one_line_is_short_and_bad_requests_are_refused()
    {
        var refused = await Transfers.CreateAsync(new StockTransferRequest(_back, _main, [new(_items[0].Sku, 4), new(_items[1].Sku, 3)]), _ct);
        Assert.Equal(StockTransferErrors.Insufficient, refused.Errors[0].Code);
        _host.Db.ChangeTracker.Clear();
        Assert.Equal((10, 0), (await OnHandAsync(_items[0].Id, _back), await OnHandAsync(_items[0].Id, _main)));
        Assert.Equal(0, await _host.Db.StockTransfers.CountAsync(_ct));

        Assert.Equal("transfer.warehouses", (await Transfers.CreateAsync(new StockTransferRequest(_main, _main, [new(_items[0].Sku, 1)]), _ct)).Errors[0].Code);
        Assert.Equal("transfer.warehouses", (await Transfers.CreateAsync(new StockTransferRequest(_back, 999, [new(_items[0].Sku, 1)]), _ct)).Errors[0].Code);
        Assert.Equal("transfer.lines", (await Transfers.CreateAsync(new StockTransferRequest(_back, _main, []), _ct)).Errors[0].Code);
        Assert.Equal("transfer.lines", (await Transfers.CreateAsync(new StockTransferRequest(_back, _main, [new(_items[0].Sku, -1)]), _ct)).Errors[0].Code);
        Assert.Equal("transfer.lines", (await Transfers.CreateAsync(new StockTransferRequest(_back, _main, [new(_items[0].Sku, 1), new(_items[0].Sku, 1)]), _ct)).Errors[0].Code);
        Assert.Equal("transfer.item", (await Transfers.CreateAsync(new StockTransferRequest(_back, _main, [new("NOPE", 1)]), _ct)).Errors[0].Code);

        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(Roles.SalesEmployee));
        Assert.Equal(StockTransferErrors.Forbidden, (await Transfers.CreateAsync(new StockTransferRequest(_back, _main, [new(_items[0].Sku, 1)]), _ct)).Errors[0].Code);
        Assert.Null(await Transfers.GetFormAsync(_ct));
    }

    [Fact]
    public async Task A_transfer_is_moved_back_once_and_only_while_the_goods_are_there()
    {
        var first = (await Transfers.CreateAsync(new StockTransferRequest(_back, _main, [new(_items[0].Sku, 5)]), _ct)).Value;
        var back = await Transfers.ReverseAsync(first, _ct);
        Assert.True(back.IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.Equal((10, 0), (await OnHandAsync(_items[0].Id, _back), await OnHandAsync(_items[0].Id, _main)));
        Assert.Equal((first, false), ((await Transfers.GetAsync(back.Value, _ct))!.ReversesTransferId, (await Transfers.GetAsync(back.Value, _ct))!.CanReverse));
        Assert.Equal(back.Value, (await Transfers.GetAsync(first, _ct))!.ReversedById);
        Assert.Equal("transfer.reverse", (await Transfers.ReverseAsync(first, _ct)).Errors[0].Code);
        Assert.Equal("transfer.reverse", (await Transfers.ReverseAsync(back.Value, _ct)).Errors[0].Code);

        // Once the goods have moved on, there is nothing to bring back.
        var second = (await Transfers.CreateAsync(new StockTransferRequest(_back, _main, [new(_items[0].Sku, 3)]), _ct)).Value;
        Assert.True((await Transfers.CreateAsync(new StockTransferRequest(_main, _back, [new(_items[0].Sku, 2)]), _ct)).IsSuccess);
        Assert.Equal(StockTransferErrors.Insufficient, (await Transfers.ReverseAsync(second, _ct)).Errors[0].Code);
        Assert.Equal(4, (await Transfers.ListAsync(new StockTransferQuery(_main), _ct)).TotalCount);
    }
}
