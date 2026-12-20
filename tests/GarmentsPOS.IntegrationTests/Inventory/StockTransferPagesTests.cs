using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Inventory;

/// <summary>Stock transfers through HTTP (INV-06): move, move back, access.</summary>
public sealed class StockTransferPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"trf{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);
        return client;
    }

    private Task<int> OnHandAsync(int variantId, int warehouseId) => factory.QueryAsync(db =>
        db.StockBalances.Where(b => b.VariantId == variantId && b.WarehouseId == warehouseId).Select(b => (int?)b.QuantityOnHand).SingleOrDefaultAsync(_ct))
        .ContinueWith(t => t.Result ?? 0, TaskScheduler.Default);

    [Fact]
    public async Task An_officer_moves_stock_to_the_back_room_and_moves_it_back()
    {
        var item = await new SalesTestData(factory, _ct).ItemAsync(price: 500m, stock: 6); // in the main store
        var (main, back) = await factory.QueryAsync(async db => (
            await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct),
            await db.Warehouses.Where(w => !w.IsDefault).Select(w => w.Id).FirstAsync(_ct)));
        using var officer = await SignedInAsync(Roles.InventoryOfficer);
        const string form = "/Inventory/Transfers/new";
        var page = await officer.GetStringAsync(new Uri(form, UriKind.Relative), _ct);
        Assert.DoesNotContain(" style=\"", page, StringComparison.OrdinalIgnoreCase);

        var moved = await officer.SubmitAsync(form, form, new Dictionary<string, string>
        {
            ["FromWarehouseId"] = $"{main}", ["ToWarehouseId"] = $"{back}", ["Lines[0].Code"] = item.Sku, ["Lines[0].Quantity"] = "4",
        });
        var path = moved.Headers.Location!.OriginalString;
        Assert.Matches("^/Inventory/Transfers/[0-9]+$", path);
        Assert.Equal((2, 4), (await OnHandAsync(item.VariantId, main), await OnHandAsync(item.VariantId, back)));

        var undone = await officer.SubmitAsync(path, $"{path}/reverse", new Dictionary<string, string>());
        Assert.Matches("^/Inventory/Transfers/[0-9]+$", undone.Headers.Location!.OriginalString);
        Assert.NotEqual(path, undone.Headers.Location.OriginalString);
        Assert.Equal((6, 0), (await OnHandAsync(item.VariantId, main), await OnHandAsync(item.VariantId, back)));
        Assert.Contains("Moved back by", await officer.GetStringAsync(new Uri(path, UriKind.Relative), _ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sales_staff_and_admins_cannot_move_stock()
    {
        foreach (var role in new[] { Roles.SalesEmployee, Roles.Admin })
        {
            using var client = await SignedInAsync(role);
            var response = await client.GetAsync(new Uri("/Inventory/Transfers/new", UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }
}
