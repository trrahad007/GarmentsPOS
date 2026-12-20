using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GarmentsPOS.IntegrationTests.Reports;

/// <summary>Sales report (RPT-01): managers see all sales with profit; salespeople see their own, without profit.</summary>
public sealed class SalesReportPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Managers_see_every_sale_and_salespeople_only_their_own()
    {
        var data = new SalesTestData(factory, _ct);
        var item = await data.ItemAsync(price: 400m, stock: 10);
        var (alice, _) = await data.CashierAsync(openRegister: true);
        var (bob, _) = await data.CashierAsync(openRegister: true);
        await data.SellAsync(alice, item.VariantId, 1, cash: 400m);
        await data.SellAsync(bob, item.VariantId, 3, cash: 1200m);

        var userName = $"srm{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.Manager);
        using var manager = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await manager.SignInAsync(userName, SqliteWebApplicationFactory.Password);
        var all = WebUtility.HtmlDecode(await manager.GetStringAsync(new Uri("/Reports/Sales?preset=Today&group=Month", UriKind.Relative), _ct));
        Assert.Contains("৳1,600.00", all, StringComparison.Ordinal);
        Assert.Contains("Gross profit", all, StringComparison.Ordinal);
        Assert.DoesNotContain(" style=\"", all, StringComparison.OrdinalIgnoreCase);

        var mine = WebUtility.HtmlDecode(await alice.GetStringAsync(new Uri("/Reports/Sales?preset=Today", UriKind.Relative), _ct));
        Assert.Contains("My sales", mine, StringComparison.Ordinal);
        Assert.Contains("৳400.00", mine, StringComparison.Ordinal);
        Assert.DoesNotContain("৳1,600.00", mine, StringComparison.Ordinal);
        Assert.DoesNotContain("Gross profit", mine, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Inventory_officers_have_no_sales_report()
    {
        var userName = $"sri{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.InventoryOfficer);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);
        var response = await client.GetAsync(new Uri("/Reports/Sales", UriKind.Relative), _ct);
        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }
}
