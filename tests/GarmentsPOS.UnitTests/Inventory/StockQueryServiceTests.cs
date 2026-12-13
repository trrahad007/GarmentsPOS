using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Inventory;

public sealed class StockQueryServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _productId;
    private Dictionary<string, int> _variant = [];
    private int _main;
    private int _back;

    public async ValueTask InitializeAsync()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit]);
        var category = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        _productId = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Tee", StyleCode = "TEE-1", CategoryId = category, DefaultSellingPrice = 500m }, _ct)).Value;
        var sizes = await _host.Db.Sizes.Where(s => s.Name == "S" || s.Name == "M" || s.Name == "L").Select(s => s.Id).ToListAsync(_ct);
        var colors = await _host.Db.Colors.Where(c => c.Name == "Navy" || c.Name == "Black").Select(c => c.Id).ToListAsync(_ct);
        await _host.Products.GenerateVariantsAsync(_productId, new GenerateVariantsInput { SizeIds = sizes, ColorIds = colors, ReorderLevel = 5 }, _ct);
        _variant = await _host.Db.ProductVariants.ToDictionaryAsync(v => v.Sku, v => v.Id, _ct);
        _main = await _host.Db.Warehouses.Where(w => w.Code == "MAIN").Select(w => w.Id).SingleAsync(_ct);
        _back = await _host.Db.Warehouses.Where(w => w.Code == "BACK").Select(w => w.Id).SingleAsync(_ct);

        // NVY-S: 10 main + 2 back (in stock); NVY-M: 4 main (low); NVY-L: none (out); BLC-S: 20 back; BLC-M: 6; BLC-L: 5 (low).
        var opening = _host.Scope.ServiceProvider.GetRequiredService<OpeningStockService>();
        await opening.PostAsync(new OpeningStockInput(_main, [
            new(_variant["TEE-1-NVY-S"], 10, 300m), new(_variant["TEE-1-NVY-M"], 4, 300m),
            new(_variant["TEE-1-BLC-M"], 6, 280m), new(_variant["TEE-1-BLC-L"], 5, 280m)]), _ct);
        await opening.PostAsync(new OpeningStockInput(_back, [new(_variant["TEE-1-NVY-S"], 2, 300m), new(_variant["TEE-1-BLC-S"], 20, 280m)]), _ct);
        await using var transaction = await _host.Db.Database.BeginTransactionAsync(_ct);
        await _host.Stock.DecreaseAsync(new StockMovement(_variant["TEE-1-BLC-M"], _main, 1, StockTransactionType.Sale, StockSourceType.Sale, 41), _ct);
        await transaction.CommitAsync(_ct);
        _host.Db.ChangeTracker.Clear();
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private StockQueryService Queries => _host.Scope.ServiceProvider.GetRequiredService<StockQueryService>();

    [Fact]
    public async Task Product_rows_total_quantities_alerts_and_value()
    {
        var row = Assert.Single((await Queries.ListProductsAsync(new StockProductQuery(), _ct)).Items);

        Assert.Equal((6, 46), (row.Variants, row.OnHand)); // 12 + 4 + 0 + 20 + 5 + 5
        Assert.Equal((3, 1), (row.LowCount, row.OutCount)); // NVY-M 4, BLC-L 5, BLC-M 5 low; NVY-L out
        Assert.Equal(12 * 300m + 4 * 300m + 20 * 280m + 5 * 280m + 5 * 280m, row.Value);

        var main = Assert.Single((await Queries.ListProductsAsync(new StockProductQuery(WarehouseId: _main), _ct)).Items);
        Assert.Equal(24, main.OnHand);
        Assert.Equal(2, main.OutCount); // NVY-L and BLC-S have none in the main store
    }

    [Fact]
    public async Task The_low_only_filter_hides_products_that_are_fully_stocked()
    {
        Assert.Single((await Queries.ListProductsAsync(new StockProductQuery(LowOnly: true), _ct)).Items);

        foreach (var variant in await _host.Db.ProductVariants.ToListAsync(_ct))
        {
            variant.ReorderLevel = 0;
        }

        await _host.Db.SaveChangesAsync(_ct);
        Assert.Single((await Queries.ListProductsAsync(new StockProductQuery(LowOnly: true), _ct)).Items); // NVY-L is still out

        await _host.Db.ProductVariants.Where(v => v.Id == _variant["TEE-1-NVY-L"]).ExecuteUpdateAsync(s => s.SetProperty(v => v.IsActive, false), _ct);
        Assert.Empty((await Queries.ListProductsAsync(new StockProductQuery(LowOnly: true), _ct)).Items);
    }

    [Fact]
    public async Task Product_stock_gives_a_size_by_colour_grid_per_warehouse()
    {
        var stock = (await Queries.GetProductAsync(_productId, _ct))!;

        Assert.Equal(["S", "M", "L"], stock.Sizes.Select(s => s.Name));
        Assert.Equal(["Black", "Navy"], stock.Colors.Select(c => c.Name));
        var navyS = stock.Find(stock.Sizes[0].Id, stock.Colors[1].Id)!;
        Assert.Equal((12, 10, 2), (navyS.Total, navyS.In(_main), navyS.In(_back)));
        Assert.Equal(0, stock.Find(stock.Sizes[2].Id, stock.Colors[1].Id)!.Total);
        Assert.Equal(300m, navyS.AverageCost);
        Assert.Null(await Queries.GetProductAsync(99_999, _ct));
    }

    [Fact]
    public async Task Low_stock_lists_emptiest_items_first()
    {
        var rows = (await Queries.ListLowStockAsync(new LowStockQuery(), _ct)).Items;

        Assert.Equal(["TEE-1-NVY-L", "TEE-1-NVY-M", "TEE-1-BLC-L", "TEE-1-BLC-M"], rows.Select(r => r.Sku));
        Assert.Equal(StockLevel.Out, rows[0].Level);
        Assert.Equal(6, rows[0].Shortfall);
        Assert.Equal(2, rows[1].Shortfall);

        var back = (await Queries.ListLowStockAsync(new LowStockQuery(WarehouseId: _back), _ct)).Items;
        Assert.DoesNotContain(back, r => r.Sku == "TEE-1-BLC-S"); // 20 in the back store
        Assert.Contains(back, r => r.Sku == "TEE-1-NVY-S" && r.OnHand == 2); // fine overall, low in the back store
        Assert.Contains(back, r => r.Sku == "TEE-1-BLC-L" && r.OnHand == 0);
    }

    [Fact]
    public async Task Movements_are_newest_first_with_filters_and_names()
    {
        var all = await Queries.ListMovementsAsync(new MovementQuery(), _ct);
        Assert.Equal(7, all.TotalCount);
        Assert.Equal(StockTransactionType.Sale, all.Items[0].Type);
        Assert.Equal((-1, 5, 41), (all.Items[0].Change, all.Items[0].BalanceAfter, all.Items[0].SourceId));

        Assert.Equal(2, (await Queries.ListMovementsAsync(new MovementQuery(WarehouseId: _back), _ct)).TotalCount);
        Assert.Equal(6, (await Queries.ListMovementsAsync(new MovementQuery(Type: StockTransactionType.OpeningBalance), _ct)).TotalCount);
        Assert.Equal(2, (await Queries.ListMovementsAsync(new MovementQuery(Search: "NVY-S"), _ct)).TotalCount);
        Assert.Equal(2, (await Queries.ListMovementsAsync(new MovementQuery(VariantId: _variant["TEE-1-BLC-M"]), _ct)).TotalCount);

        var today = _host.Calendar.Today;
        Assert.Equal(7, (await Queries.ListMovementsAsync(new MovementQuery(From: today, To: today), _ct)).TotalCount);
        Assert.Equal(0, (await Queries.ListMovementsAsync(new MovementQuery(From: today.AddDays(1)), _ct)).TotalCount);
        Assert.Equal(7, (await Queries.ListMovementsAsync(new MovementQuery(From: today, To: today.AddDays(-3)), _ct)).TotalCount); // swapped range
    }

    [Fact]
    public async Task The_summary_counts_units_alerts_and_value_from_the_ledger()
    {
        var summary = await Queries.GetSummaryAsync(_ct);

        Assert.Equal((46, 5, 3, 1), (summary.UnitsOnHand, summary.VariantsInStock, summary.LowCount, summary.OutCount));
        Assert.Equal(12 * 300m + 4 * 300m + 30 * 280m, summary.Value);
        Assert.Equal(6, summary.RecentMovements.Count);
        Assert.Equal("TEE-1-NVY-L", summary.LowStock[0].Sku);
    }

    [Theory]
    [InlineData(0, 5, StockLevel.Out)]
    [InlineData(5, 5, StockLevel.Low)]
    [InlineData(6, 5, StockLevel.InStock)]
    [InlineData(1, 0, StockLevel.InStock)]
    public void Stock_levels(int onHand, int reorder, StockLevel expected) => Assert.Equal(expected, StockLevels.Of(onHand, reorder));
}
