using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GarmentsPOS.IntegrationTests.Reports;

/// <summary>The inventory report (RPT-04) from real stock and a real sale. Own database per class.</summary>
public sealed class InventoryReportPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"irp{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }

    [Fact]
    public async Task The_report_values_stock_shows_movements_and_lists_items_not_sold()
    {
        var data = new SalesTestData(factory, _ct);
        var sold = await data.ItemAsync(price: 400m, stock: 5);
        var unsold = await data.ItemAsync(price: 600m, stock: 2);
        var (cashier, _) = await data.CashierAsync(openRegister: true);
        await data.SellAsync(cashier, sold.VariantId, 1, cash: 400m);
        using var officer = await SignedInAsync(Roles.InventoryOfficer);

        var html = WebUtility.HtmlDecode(await officer.GetStringAsync(new Uri("/Reports/Inventory?preset=Today", UriKind.Relative), _ct));

        Assert.Contains("৳2,800.00", html, StringComparison.Ordinal); // at selling price: 4 × 400 + 2 × 600
        Assert.Contains("Opening stock", html, StringComparison.Ordinal);
        Assert.Contains(">Sale<", html, StringComparison.Ordinal);
        var slow = html[html.IndexOf("id=\"inv-slow\"", StringComparison.Ordinal)..];
        Assert.Contains(unsold.Sku, slow, StringComparison.Ordinal);
        Assert.DoesNotContain(sold.Sku, slow, StringComparison.Ordinal);
        Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
    }

    [Fact]
    public async Task Sales_staff_cannot_open_the_inventory_report()
    {
        using var client = await SignedInAsync(Roles.SalesEmployee);

        var response = await client.GetAsync(new Uri("/Reports/Inventory", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }
}
