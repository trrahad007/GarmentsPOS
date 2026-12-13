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
