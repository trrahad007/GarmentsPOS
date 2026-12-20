using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.IntegrationTests.Database;

/// <summary>INV-06: transfers racing in opposite directions on real SQL Server neither deadlock nor lose stock.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class TransferDatabaseTests(SqlServerFixture sqlServer)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Transfers_in_opposite_directions_at_once_keep_every_unit()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "transferrace", new AmbientUser());
        await provider.InitializeDatabaseAsync(cancellationToken: _ct);
        var (variants, main, back) = await SetUpAsync(provider);
        var officer = new StaffUser("officer", 0, RolePermissionMap.For(Roles.InventoryOfficer).ToHashSet(StringComparer.Ordinal));

        // Sixteen transfers of both items at once, half each way, lines listed in both orders.
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(async i =>
        {
            await Task.Yield();
            AmbientUser.Current = officer;
            await using var scope = provider.CreateAsyncScope();
            var (from, to) = i % 2 == 0 ? (main, back) : (back, main);
            var lines = (i % 4 < 2 ? variants : [.. variants.AsEnumerable().Reverse()]).Select(v => new StockTransferLineRequest(v.Sku, 1)).ToList();
            return await scope.ServiceProvider.GetRequiredService<StockTransferService>().CreateAsync(new StockTransferRequest(from, to, lines), _ct);
        }));

        Assert.All(results, r => Assert.True(r.IsSuccess, r.IsFailure ? r.Errors[0].Message : null));
        await using var check = provider.CreateAsyncScope();
        var stock = check.ServiceProvider.GetRequiredService<StockService>();
        foreach (var (id, _) in variants)
        {
            Assert.Equal(20, await stock.GetOnHandAsync(id, main, _ct) + await stock.GetOnHandAsync(id, back, _ct));
            Assert.Equal(10, await stock.GetOnHandAsync(id, main, _ct)); // as many went each way
        }

        Assert.Empty(await stock.FindMismatchesAsync(_ct));
        Assert.Equal(16, await check.ServiceProvider.GetRequiredService<AppDbContext>().StockTransfers.CountAsync(_ct));
    }

    /// <summary>Two items with 10 units in each warehouse.</summary>
    private async Task<(IReadOnlyList<(int Id, string Sku)> Variants, int Main, int Back)> SetUpAsync(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = await db.Categories.FirstAsync(c => c.SizeGroup == SizeGroup.Alpha, _ct);
        var size = await db.Sizes.FirstAsync(s => s.Name == "M", _ct);
        var color = await db.Colors.FirstAsync(c => c.Name == "Navy", _ct);
        var main = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        var back = await db.Warehouses.Where(w => !w.IsDefault).Select(w => w.Id).FirstAsync(_ct);
        var products = Enumerable.Range(0, 2).Select(_ =>
        {
            var code = "T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
            var product = new Product { Name = "Transfer tee " + code, StyleCode = code, CategoryId = category.Id };
            product.Variants.Add(new ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = code + "-NVY-M", AverageCost = 300m });
            return product;
        }).ToList();
        db.Products.AddRange(products);
        await db.SaveChangesAsync(_ct);
        var stock = scope.ServiceProvider.GetRequiredService<StockService>();
        await using var transaction = await db.Database.BeginTransactionAsync(_ct);
        foreach (var variant in products.Select(p => p.Variants[0].Id).Order())
        {
            foreach (var warehouse in new[] { main, back }.Order())
            {
                Assert.True((await stock.IncreaseAsync(new StockMovement(variant, warehouse, 10, StockTransactionType.OpeningBalance, StockSourceType.OpeningBalance, UnitCost: 300m), _ct)).IsSuccess);
            }
        }

        await transaction.CommitAsync(_ct);
        return (products.Select(p => (p.Variants[0].Id, p.Variants[0].Sku)).ToList(), main, back);
    }
}
