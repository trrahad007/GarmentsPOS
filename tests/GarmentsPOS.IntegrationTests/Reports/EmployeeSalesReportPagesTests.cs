using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Reports;

/// <summary>Employee sales report (RPT-05) from real POS sales. Own database per class.</summary>
public sealed class EmployeeSalesReportPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"esr{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }

    [Fact]
    public async Task Each_salesperson_has_their_own_row_largest_first()
    {
        var data = new SalesTestData(factory, _ct);
        var item = await data.ItemAsync(price: 400m, stock: 10);
        var (alice, aliceId) = await data.CashierAsync(openRegister: true);
        var (bob, bobId) = await data.CashierAsync(openRegister: true);
        await data.SellAsync(alice, item.VariantId, 1, cash: 400m);
        await data.SellAsync(bob, item.VariantId, 3, cash: 1200m);
        var (aliceName, bobName) = await factory.QueryAsync(async db => (
            await db.Employees.Where(e => e.Id == aliceId).Select(e => e.FullName).SingleAsync(_ct),
            await db.Employees.Where(e => e.Id == bobId).Select(e => e.FullName).SingleAsync(_ct)));
        using var manager = await SignedInAsync(Roles.Manager);

        var html = WebUtility.HtmlDecode(await manager.GetStringAsync(new Uri("/Reports/Employees?preset=Today", UriKind.Relative), _ct));

        Assert.Contains("৳1,600.00", html, StringComparison.Ordinal);
        Assert.Contains("৳1,200.00", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf(bobName, StringComparison.Ordinal) < html.IndexOf(aliceName, StringComparison.Ordinal), "largest net sales first");
        Assert.Contains("Gross profit", html, StringComparison.Ordinal); // managers hold reports.profit
        Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
    }

    [Theory]
    [InlineData(Roles.SalesEmployee)]
    [InlineData(Roles.InventoryOfficer)]
    public async Task Staff_without_reports_employees_are_refused(string role)
    {
        using var client = await SignedInAsync(role);

        var response = await client.GetAsync(new Uri("/Reports/Employees", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }
}
