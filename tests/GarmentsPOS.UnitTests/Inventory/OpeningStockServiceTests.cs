using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Infrastructure.Seeding;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Inventory;

public sealed class OpeningStockServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _productId;
    private int[] _variants = [];
    private int _main;
    private int _back;

    public async ValueTask InitializeAsync()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit]);
        var category = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        _productId = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Tee", StyleCode = "TEE-1", CategoryId = category, DefaultSellingPrice = 500m }, _ct)).Value;
        var sizes = await _host.Db.Sizes.Where(s => s.Name == "S" || s.Name == "M" || s.Name == "L").Select(s => s.Id).ToListAsync(_ct);
        var navy = await _host.Db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).ToListAsync(_ct);
        await _host.Products.GenerateVariantsAsync(_productId, new GenerateVariantsInput { SizeIds = sizes, ColorIds = navy }, _ct);
        _variants = await _host.Db.ProductVariants.OrderBy(v => v.Id).Select(v => v.Id).ToArrayAsync(_ct);
        _main = await _host.Db.Warehouses.Where(w => w.Code == "MAIN").Select(w => w.Id).SingleAsync(_ct);
        _back = await _host.Db.Warehouses.Where(w => w.Code == "BACK").Select(w => w.Id).SingleAsync(_ct);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private OpeningStockService Opening => _host.Scope.ServiceProvider.GetRequiredService<OpeningStockService>();

    private async Task<Application.Common.Results.Result<OpeningStockPosted>> PostAsync(int warehouse, params OpeningStockLine[] lines)
    {
        var result = await Opening.PostAsync(new OpeningStockInput(warehouse, lines, "Count 1 Jan"), _ct);
        _host.Db.ChangeTracker.Clear();
        return result;
    }

    [Fact]
    public async Task Posting_writes_opening_movements_and_skips_empty_lines()
    {
        var result = await PostAsync(_main, new(_variants[0], 10, 300m), new(_variants[1], 0), new(_variants[2], 4));

        Assert.Equal(new OpeningStockPosted(2, 14), result.Value);
        var ledger = await _host.Db.StockTransactions.AsNoTracking().OrderBy(t => t.VariantId).ToListAsync(_ct);
        Assert.Equal([10, 4], ledger.Select(t => t.QuantityChange));
        Assert.All(ledger, t =>
        {
            Assert.Equal(StockTransactionType.OpeningBalance, t.TransactionType);
            Assert.Equal(StockSourceType.OpeningBalance, t.SourceType);
            Assert.Equal("Count 1 Jan", t.Notes);
        });
        Assert.Equal(300m, ledger[0].UnitCost);
        Assert.Empty(await _host.Stock.FindMismatchesAsync(_ct));
    }

    [Fact]
    public async Task Unit_costs_set_the_weighted_average_cost_across_warehouses()
    {
        await PostAsync(_main, new OpeningStockLine(_variants[0], 10, 300m));
        await PostAsync(_back, new OpeningStockLine(_variants[0], 30, 340m));

        var average = await _host.Db.ProductVariants.Where(v => v.Id == _variants[0]).Select(v => v.AverageCost).SingleAsync(_ct);

        Assert.Equal(330m, average); // (10 × 300 + 30 × 340) / 40
    }

    [Fact]
    public async Task A_variant_can_only_get_opening_stock_once_per_warehouse()
    {
        await PostAsync(_main, new OpeningStockLine(_variants[0], 5));

        var again = await PostAsync(_main, new OpeningStockLine(_variants[1], 2), new OpeningStockLine(_variants[0], 5));
        var otherWarehouse = await PostAsync(_back, new OpeningStockLine(_variants[0], 5));

        Assert.Equal("opening.has_history", Assert.Single(again.Errors).Code);
        Assert.Contains("TEE-1-NVY-S", again.Errors[0].Message, StringComparison.Ordinal);
        Assert.True(otherWarehouse.IsSuccess);
        Assert.Equal(0, await _host.Stock.GetOnHandAsync(_variants[1], _main, _ct)); // nothing from the refused batch
    }

    [Fact]
    public async Task Opening_stock_closes_once_a_sale_exists()
    {
        await PostAsync(_main, new OpeningStockLine(_variants[0], 5));
        await using (var transaction = await _host.Db.Database.BeginTransactionAsync(_ct))
        {
            await _host.Stock.DecreaseAsync(new StockMovement(_variants[0], _main, 1, StockTransactionType.Sale, StockSourceType.Sale), _ct);
            await transaction.CommitAsync(_ct);
        }

        var result = await PostAsync(_back, new OpeningStockLine(_variants[1], 3));

        Assert.False(await Opening.IsOpenAsync(_ct));
        Assert.Equal("opening.closed", Assert.Single(result.Errors).Code);
    }

    [Theory]
    [InlineData(-1, null, "opening.quantity")]
    [InlineData(100_001, null, "opening.quantity")]
    [InlineData(1, -5.0, "opening.cost")]
    [InlineData(1, 1.23456, "opening.cost")]
    public async Task Invalid_lines_are_refused(int quantity, double? cost, string error)
    {
        var result = await PostAsync(_main, new OpeningStockLine(_variants[0], quantity, (decimal?)cost));

        Assert.Equal(error, Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task Empty_duplicate_inactive_and_unknown_inputs_are_refused()
    {
        var variant = await _host.Db.ProductVariants.SingleAsync(v => v.Id == _variants[2], _ct);
        variant.IsActive = false;
        await _host.Db.SaveChangesAsync(_ct);

        Assert.Equal("opening.empty", (await PostAsync(_main, new OpeningStockLine(_variants[0], 0))).Errors[0].Code);
        Assert.Equal("opening.duplicate", (await PostAsync(_main, new(_variants[0], 1), new(_variants[0], 2))).Errors[0].Code);
        Assert.Equal("opening.inactive", (await PostAsync(_main, new OpeningStockLine(_variants[2], 1))).Errors[0].Code);
        Assert.Equal("opening.variant", (await PostAsync(_main, new OpeningStockLine(99_999, 1))).Errors[0].Code);
        Assert.Equal("opening.warehouse", (await PostAsync(99_999, new OpeningStockLine(_variants[0], 1))).Errors[0].Code);
        Assert.False(await _host.Db.StockTransactions.AnyAsync(_ct));
    }

    [Fact]
    public async Task The_sheet_shows_stock_and_history_for_the_chosen_warehouse()
    {
        await PostAsync(_back, new OpeningStockLine(_variants[1], 7));

        var main = (await Opening.GetSheetAsync(_productId, null, _ct))!;
        var back = (await Opening.GetSheetAsync(_productId, _back, _ct))!;

        Assert.Equal("MAIN", main.Warehouse.Code);
        Assert.All(main.Rows, r => Assert.False(r.HasHistoryHere));
        var row = back.Rows.Single(r => r.VariantId == _variants[1]);
        Assert.Equal((7, true), (row.OnHandHere, row.HasHistoryHere));
        Assert.Equal(["TEE-1-NVY-S", "TEE-1-NVY-M", "TEE-1-NVY-L"], back.Rows.Select(r => r.Sku));
        Assert.Null(await Opening.GetSheetAsync(99_999, null, _ct));
    }
}

public sealed class DemoCatalogSeederTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _host.ReferenceSeeder.SeedAsync(_ct);

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private DemoCatalogSeeder Seeder => _host.Scope.ServiceProvider.GetRequiredService<DemoCatalogSeeder>();

    [Fact]
    public async Task Demo_catalog_creates_products_variants_and_reconciled_opening_stock_once()
    {
        await Seeder.SeedAsync(_ct);
        await Seeder.SeedAsync(_ct);

        Assert.Equal(DemoCatalogSeeder.Products.Count, await _host.Db.Products.CountAsync(_ct));
        var expectedVariants = DemoCatalogSeeder.Products.Sum(p => p.Sizes.Length * p.Colors.Length);
        Assert.Equal(expectedVariants, await _host.Db.ProductVariants.CountAsync(_ct));
        Assert.True(await _host.Db.StockTransactions.AnyAsync(_ct));
        Assert.All(await _host.Db.StockTransactions.ToListAsync(_ct), t => Assert.Equal(StockTransactionType.OpeningBalance, t.TransactionType));
        Assert.Empty(await _host.Stock.FindMismatchesAsync(_ct));

        // Some items are out of stock in the shop, so low-stock lists have something to show.
        var main = await _host.Db.Warehouses.Where(w => w.Code == "MAIN").Select(w => w.Id).SingleAsync(_ct);
        var stocked = await _host.Db.StockBalances.CountAsync(b => b.WarehouseId == main, _ct);
        Assert.InRange(stocked, expectedVariants / 2, expectedVariants - 1);
        Assert.True(await _host.Db.ProductVariants.AllAsync(v => v.AverageCost > 0 || !_host.Db.StockBalances.Any(b => b.VariantId == v.Id), _ct));
    }

    [Fact]
    public async Task A_product_the_shop_already_has_under_a_demo_style_code_is_left_alone()
    {
        var caps = await _host.Db.Categories.Where(c => c.Name == "Caps").Select(c => c.Id).SingleAsync(_ct);
        _host.Db.Products.Add(new Product { Name = "Our own cap", StyleCode = "ACC-802", CategoryId = caps, DefaultSellingPrice = 400m });
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.ChangeTracker.Clear();

        await Seeder.SeedAsync(_ct);

        var cap = await _host.Db.Products.Include(p => p.Variants).SingleAsync(p => p.StyleCode == "ACC-802", _ct);
        Assert.Equal("Our own cap", cap.Name);
        Assert.Empty(cap.Variants);
        Assert.Equal(DemoCatalogSeeder.Products.Count, await _host.Db.Products.CountAsync(_ct));
    }

    [Theory]
    [InlineData("SHR-101-NVY-M")]
    [InlineData("KID-702-PNK-4Y")]
    public void Demo_quantities_are_stable_and_in_range(string sku)
    {
        var first = DemoCatalogSeeder.DemoQuantity(sku, "MAIN", 24);

        Assert.Equal(first, DemoCatalogSeeder.DemoQuantity(sku, "MAIN", 24));
        Assert.InRange(first, 0, 24);
    }
}
