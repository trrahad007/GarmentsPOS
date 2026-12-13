using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.UnitTests.Inventory;

public sealed class StockServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _productId;
    private int _variantId;
    private int _otherVariantId;
    private int _main;
    private int _back;

    public async ValueTask InitializeAsync()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit]);
        var category = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        _productId = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Tee", StyleCode = "TEE-1", CategoryId = category, DefaultSellingPrice = 500m }, _ct)).Value;
        var sizes = await _host.Db.Sizes.Where(s => s.Name == "M" || s.Name == "L").Select(s => s.Id).ToListAsync(_ct);
        var navy = await _host.Db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).ToListAsync(_ct);
        await _host.Products.GenerateVariantsAsync(_productId, new GenerateVariantsInput { SizeIds = sizes, ColorIds = navy }, _ct);
        var variants = await _host.Db.ProductVariants.OrderBy(v => v.Id).Select(v => v.Id).ToListAsync(_ct);
        (_variantId, _otherVariantId) = (variants[0], variants[1]);
        _main = await _host.Db.Warehouses.Where(w => w.Code == "MAIN").Select(w => w.Id).SingleAsync(_ct);
        _back = await _host.Db.Warehouses.Where(w => w.Code == "BACK").Select(w => w.Id).SingleAsync(_ct);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private StockMovement In(int quantity, int? warehouse = null, int? variant = null) =>
        new(variant ?? _variantId, warehouse ?? _main, quantity, StockTransactionType.OpeningBalance, StockSourceType.OpeningBalance, UnitCost: 320m);

    private StockMovement Out(int quantity, int? warehouse = null) =>
        new(_variantId, warehouse ?? _main, quantity, StockTransactionType.Sale, StockSourceType.Sale, SourceId: 7, SourceLineId: 3);

    /// <summary>Runs <paramref name="action"/> in a transaction, committing only when it succeeds (as a document service would).</summary>
    private async Task<T> InTransactionAsync<T>(Func<Task<T>> action, bool commit = true)
    {
        await using var transaction = await _host.Db.Database.BeginTransactionAsync(_ct);
        var result = await action();
        if (commit)
        {
            await transaction.CommitAsync(_ct);
        }
        else
        {
            await transaction.RollbackAsync(_ct);
        }

        _host.Db.ChangeTracker.Clear();
        return result;
    }

    [Fact]
    public async Task Reference_data_seeds_one_default_sellable_warehouse_and_a_back_store()
    {
        var warehouses = await _host.Db.Warehouses.AsNoTracking().OrderBy(w => w.Code).ToListAsync(_ct);

        Assert.Equal(["BACK", "MAIN"], warehouses.Select(w => w.Code));
        var main = warehouses.Single(w => w.Code == "MAIN");
        Assert.True(main.IsDefault && main.IsSellable);
        Assert.False(warehouses.Single(w => w.Code == "BACK").IsSellable);

        await _host.ReferenceSeeder.SeedAsync(_ct);
        Assert.Equal(2, await _host.Db.Warehouses.CountAsync(_ct));
    }

    [Fact]
    public async Task Increases_create_the_balance_and_every_change_writes_a_ledger_row()
    {
        var first = await InTransactionAsync(() => _host.Stock.IncreaseAsync(In(10), _ct));
        var second = await InTransactionAsync(() => _host.Stock.IncreaseAsync(In(5), _ct));
        var sale = await InTransactionAsync(() => _host.Stock.DecreaseAsync(Out(3), _ct));

        Assert.Equal(10, first.Value.BalanceAfter);
        Assert.Equal(15, second.Value.BalanceAfter);
        Assert.Equal(12, sale.Value.BalanceAfter);
        Assert.Equal(12, await _host.Stock.GetOnHandAsync(_variantId, _main, _ct));

        var ledger = await _host.Db.StockTransactions.AsNoTracking().OrderBy(t => t.Id).ToListAsync(_ct);
        Assert.Equal([10, 5, -3], ledger.Select(t => t.QuantityChange));
        Assert.Equal([10, 15, 12], ledger.Select(t => t.BalanceAfter));
        var saleRow = ledger[2];
        Assert.Equal(StockTransactionType.Sale, saleRow.TransactionType);
        Assert.Equal((StockSourceType.Sale, 7, 3), (saleRow.SourceType, saleRow.SourceId, saleRow.SourceLineId));
        Assert.Equal(_host.User.UserId, saleRow.CreatedById);
        Assert.Equal(320m, ledger[0].UnitCost);
        Assert.Empty(await _host.Stock.FindMismatchesAsync(_ct));
    }

    [Fact]
    public async Task Balances_are_kept_per_warehouse()
    {
        await InTransactionAsync(() => _host.Stock.IncreaseAsync(In(4, _main), _ct));
        await InTransactionAsync(() => _host.Stock.IncreaseAsync(In(9, _back), _ct));

        var shortInMain = await InTransactionAsync(() => _host.Stock.DecreaseAsync(Out(5, _main), _ct));

        Assert.Equal(StockErrors.Insufficient, Assert.Single(shortInMain.Errors).Code);
        Assert.Equal(4, await _host.Stock.GetOnHandAsync(_variantId, _main, _ct));
        Assert.Equal(9, await _host.Stock.GetOnHandAsync(_variantId, _back, _ct));
    }

    [Fact]
    public async Task A_short_sale_changes_nothing_and_says_what_is_available()
    {
        await InTransactionAsync(() => _host.Stock.IncreaseAsync(In(2), _ct));

        var result = await InTransactionAsync(() => _host.Stock.DecreaseAsync(Out(3), _ct));

        var error = Assert.Single(result.Errors);
        Assert.Equal(StockErrors.Insufficient, error.Code);
        Assert.Equal("Not enough stock of TEE-1-NVY-M: 2 available, 3 needed.", error.Message);
        Assert.Equal(2, await _host.Stock.GetOnHandAsync(_variantId, _main, _ct));
        Assert.Equal(1, await _host.Db.StockTransactions.CountAsync(_ct));
    }

    [Fact]
    public async Task Selling_an_item_never_received_fails_cleanly()
    {
        var result = await InTransactionAsync(() => _host.Stock.DecreaseAsync(Out(1), _ct));

        Assert.Equal(StockErrors.Insufficient, Assert.Single(result.Errors).Code);
        Assert.False(await _host.Db.StockBalances.AnyAsync(_ct));
    }

    [Fact]
    public async Task A_rolled_back_document_leaves_stock_and_ledger_untouched()
    {
        await InTransactionAsync(() => _host.Stock.IncreaseAsync(In(5), _ct));

        await InTransactionAsync(async () =>
        {
            Assert.True((await _host.Stock.DecreaseAsync(Out(2), _ct)).IsSuccess);
            Assert.True((await _host.Stock.DecreaseAsync(Out(3), _ct)).IsSuccess);
            return 0;
        }, commit: false);

        Assert.Equal(5, await _host.Stock.GetOnHandAsync(_variantId, _main, _ct));
        Assert.Equal(1, await _host.Db.StockTransactions.CountAsync(_ct));
    }

    [Fact]
    public async Task Stock_changes_outside_a_transaction_are_a_programming_error()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _host.Stock.IncreaseAsync(In(1), _ct));
        Assert.False(await _host.Db.StockBalances.AnyAsync(_ct));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    public async Task Quantities_must_be_positive(int quantity)
    {
        await using var transaction = await _host.Db.Database.BeginTransactionAsync(_ct);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _host.Stock.IncreaseAsync(In(quantity), _ct));
    }

    [Fact]
    public async Task A_movement_type_can_only_move_stock_in_its_own_direction()
    {
        await using var transaction = await _host.Db.Database.BeginTransactionAsync(_ct);

        await Assert.ThrowsAsync<ArgumentException>(() => _host.Stock.IncreaseAsync(Out(1), _ct));
        await Assert.ThrowsAsync<ArgumentException>(() => _host.Stock.DecreaseAsync(In(1), _ct));
    }

    [Fact]
    public async Task Inactive_or_unknown_warehouses_and_removed_variants_are_refused()
    {
        var back = await _host.Db.Warehouses.SingleAsync(w => w.Id == _back, _ct);
        back.IsActive = false;
        await _host.Db.SaveChangesAsync(_ct);
        Assert.True((await _host.Products.RemoveVariantAsync(_productId, _otherVariantId, _ct)).IsSuccess);

        var inactive = await InTransactionAsync(() => _host.Stock.IncreaseAsync(In(1, _back), _ct));
        var unknown = await InTransactionAsync(() => _host.Stock.IncreaseAsync(In(1, 9999), _ct));
        var removed = await InTransactionAsync(() => _host.Stock.IncreaseAsync(In(1, variant: _otherVariantId), _ct));

        Assert.Equal(StockErrors.Warehouse, Assert.Single(inactive.Errors).Code);
        Assert.Equal(StockErrors.Warehouse, Assert.Single(unknown.Errors).Code);
        Assert.Equal(StockErrors.Variant, Assert.Single(removed.Errors).Code);
        Assert.False(await _host.Db.StockTransactions.AnyAsync(_ct));
    }

    [Fact]
    public async Task Ledger_rows_cannot_be_changed_or_deleted()
    {
        await InTransactionAsync(() => _host.Stock.IncreaseAsync(In(3), _ct));
        var row = await _host.Db.StockTransactions.SingleAsync(_ct);

        row.QuantityChange = 30;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _host.Db.SaveChangesAsync(_ct));
        _host.Db.ChangeTracker.Clear();

        _host.Db.StockTransactions.Remove(await _host.Db.StockTransactions.SingleAsync(_ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _host.Db.SaveChangesAsync(_ct));
        _host.Db.ChangeTracker.Clear();

        Assert.Equal(3, await _host.Db.StockTransactions.Select(t => t.QuantityChange).SingleAsync(_ct));
    }

    [Fact]
    public async Task The_database_refuses_negative_balances_even_if_code_bypasses_the_service()
    {
        await InTransactionAsync(() => _host.Stock.IncreaseAsync(In(1), _ct));

        await Assert.ThrowsAnyAsync<Exception>(() => _host.Db.StockBalances
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.QuantityOnHand, -1), _ct));
    }

    [Fact]
    public async Task Reconciliation_reports_balances_that_disagree_with_the_ledger()
    {
        await InTransactionAsync(() => _host.Stock.IncreaseAsync(In(6), _ct));
        await _host.Db.StockBalances.ExecuteUpdateAsync(s => s.SetProperty(b => b.QuantityOnHand, 4), _ct); // simulated bypass

        var mismatch = Assert.Single(await _host.Stock.FindMismatchesAsync(_ct));

        Assert.Equal(new StockMismatch(_variantId, _main, 4, 6), mismatch);
    }

    [Fact]
    public async Task Products_and_variants_with_stock_history_cannot_be_removed()
    {
        await InTransactionAsync(() => _host.Stock.IncreaseAsync(In(2), _ct));
        await InTransactionAsync(() => _host.Stock.DecreaseAsync(Out(2), _ct)); // sold out, but it has history

        var variant = await _host.Products.RemoveVariantAsync(_productId, _variantId, _ct);
        var product = await _host.Products.DeleteAsync(_productId, _ct);

        Assert.Equal("variant.has_stock", Assert.Single(variant.Errors).Code);
        Assert.Equal("product.has_stock", Assert.Single(product.Errors).Code);
        Assert.True((await _host.Products.RemoveVariantAsync(_productId, _otherVariantId, _ct)).IsSuccess);
    }
}
