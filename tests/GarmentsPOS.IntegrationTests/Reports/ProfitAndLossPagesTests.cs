using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GarmentsPOS.IntegrationTests.Reports;

/// <summary>Profit and loss page (RPT-02): a manager sees today's sale; other roles are refused.</summary>
public sealed class ProfitAndLossPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"pl{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);
        return client;
    }

    [Fact]
    public async Task A_manager_sees_todays_sale_in_profit_and_loss()
    {
        var data = new SalesTestData(factory, _ct);
        var item = await data.ItemAsync(price: 750m, stock: 5);
        var (cashier, _) = await data.CashierAsync(openRegister: true);
        await data.SellAsync(cashier, item.VariantId, 2, cash: 1500m);

        using var manager = await SignedInAsync(Roles.Manager);
        var page = System.Net.WebUtility.HtmlDecode(await manager.GetStringAsync(new Uri("/Reports/ProfitAndLoss?preset=Today", UriKind.Relative), _ct));
        Assert.Contains("Net revenue", page, StringComparison.Ordinal);
        Assert.Contains("৳1,500.00", page, StringComparison.Ordinal);
        Assert.DoesNotContain(" style=\"", page, StringComparison.OrdinalIgnoreCase);

        var badRange = await manager.GetStringAsync(new Uri("/Reports/ProfitAndLoss?preset=Custom&from=2026-12-10&to=2026-12-01", UriKind.Relative), _ct);
        Assert.Contains("Choose a start and an end date", badRange, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sales_and_inventory_staff_cannot_see_profit_and_loss()
    {
        foreach (var role in new[] { Roles.SalesEmployee, Roles.InventoryOfficer })
        {
            using var client = await SignedInAsync(role);
            var response = await client.GetAsync(new Uri("/Reports/ProfitAndLoss", UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }
}
