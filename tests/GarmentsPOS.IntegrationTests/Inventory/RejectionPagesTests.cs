using System.Net;
using System.Text.RegularExpressions;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Inventory;

/// <summary>The rejections register through HTTP (INV-04): list, write off, restock, access.</summary>
public sealed partial class RejectionPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private Task<string> GetAsync(HttpClient client, string path) => client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);

    private async Task<(int RejectionId, int VariantId, string Sku)> RejectionAsync(int quantity)
    {
        var item = await new SalesTestData(factory, _ct).ItemAsync(price: 500m, stock: 5);
        var id = await factory.QueryAsync(async db =>
        {
            var rejection = new Rejection
            {
                VariantId = item.VariantId, WarehouseId = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct),
                SourceType = RejectionSource.GoodsReceipt, SourceId = 0, Quantity = quantity,
                RejectionReasonId = await db.RejectionReasons.Select(r => r.Id).FirstAsync(_ct), RejectedAt = DateTime.UtcNow,
            };
            db.Rejections.Add(rejection);
            await db.SaveChangesAsync(_ct);
            return rejection.Id;
        });
        return (id, item.VariantId, item.Sku);
    }

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"rej{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);
        return client;
    }

    private Task<int> OnHandAsync(int variantId) =>
        factory.QueryAsync(db => db.StockBalances.Where(b => b.VariantId == variantId).Select(b => b.QuantityOnHand).SingleAsync(_ct));

    [Fact]
    public async Task An_inventory_officer_writes_off_and_a_manager_puts_repaired_goods_back()
    {
        var (id, variantId, sku) = await RejectionAsync(3);
        var path = $"/Inventory/Rejections/{id}";

        using (var officer = await SignedInAsync(Roles.InventoryOfficer))
        {
            Assert.Contains(sku, await GetAsync(officer, $"/Inventory/Rejections?q={sku}"), StringComparison.Ordinal);
            var page = await GetAsync(officer, path);
            Assert.Contains("Write off", page, StringComparison.Ordinal);
            Assert.DoesNotContain("put back into stock</button>", page, StringComparison.Ordinal);
            Assert.DoesNotContain(" style=\"", page, StringComparison.OrdinalIgnoreCase);
            var version = VersionPattern().Match(page).Groups[1].Value;

            var scrapped = await officer.SubmitAsync(path, $"{path}/scrap", new Dictionary<string, string>
            {
                ["Resolve.Version"] = version, ["Resolve.Quantity"] = "1", ["Resolve.Notes"] = "Torn beyond repair",
            });
            Assert.Equal(path, scrapped.Headers.Location?.OriginalString);
            var restock = await officer.SubmitAsync(path, $"{path}/restock", new Dictionary<string, string> { ["Resolve.Quantity"] = "1", ["Resolve.Notes"] = "x" });
            Assert.StartsWith("http://localhost/Account/AccessDenied", restock.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        using (var manager = await SignedInAsync(Roles.Manager))
        {
            var page = await GetAsync(manager, path);
            var version = VersionPattern().Match(page).Groups[1].Value;
            var restocked = await manager.SubmitAsync(path, $"{path}/restock", new Dictionary<string, string>
            {
                ["Resolve.Version"] = version, ["Resolve.Quantity"] = "2", ["Resolve.Notes"] = "Resewn",
            });
            Assert.Equal(path, restocked.Headers.Location?.OriginalString);
            var after = WebUtility.HtmlDecode(await GetAsync(manager, path));
            Assert.Contains("Repaired, back in stock", after, StringComparison.Ordinal);
            Assert.Contains("Written off", after, StringComparison.Ordinal);
        }

        Assert.Equal(7, await OnHandAsync(variantId));
    }

    [Fact]
    public async Task Sales_staff_cannot_reach_rejections()
    {
        using var client = await SignedInAsync(Roles.SalesEmployee);

        var response = await client.GetAsync(new Uri("/Inventory/Rejections", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [GeneratedRegex("name=\"Resolve.Version\" value=\"([^\"]+)\"")]
    private static partial Regex VersionPattern();
}
