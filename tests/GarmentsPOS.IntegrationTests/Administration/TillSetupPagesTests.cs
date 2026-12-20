using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Administration;

/// <summary>Payments and registers pages (SYS-03b).</summary>
public sealed class TillSetupPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"til{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }

    [Fact]
    public async Task A_manager_adds_a_payment_method_and_a_register()
    {
        using var manager = await SignedInAsync(Roles.Manager);
        var code = "M" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        var method = await manager.SubmitAsync("/Administration/Till/methods/new", "/Administration/Till/methods/new", new Dictionary<string, string>
        {
            ["Code"] = code, ["Name"] = "Upay " + code, ["RequiresReference"] = "true", ["IsActive"] = "true", ["SortOrder"] = "60",
        });
        Assert.Equal(HttpStatusCode.Redirect, method.StatusCode);
        Assert.True(await factory.QueryAsync(db => db.PaymentMethods.AnyAsync(m => m.Code == code && !m.IsCash && m.RequiresReference, _ct)));

        var main = await factory.QueryAsync(db => db.Warehouses.Where(w => w.Code == "MAIN").Select(w => w.Id).SingleAsync(_ct));
        var register = await manager.SubmitAsync("/Administration/Till/registers/new", "/Administration/Till/registers/new", new Dictionary<string, string>
        {
            ["Name"] = "Counter " + code, ["WarehouseId"] = main.ToString(System.Globalization.CultureInfo.InvariantCulture), ["IsActive"] = "true",
        });
        Assert.Equal(HttpStatusCode.Redirect, register.StatusCode);

        var page = await manager.GetStringAsync(new Uri("/Administration/Till", UriKind.Relative), _ct);
        Assert.Contains("Upay " + code, page, StringComparison.Ordinal);
        Assert.Contains("Counter " + code, page, StringComparison.Ordinal);
        Assert.DoesNotContain("EXCHANGE", page, StringComparison.Ordinal);
        foreach (var html in new[] { page, await manager.GetStringAsync(new Uri("/Administration/Till/methods/new", UriKind.Relative), _ct), await manager.GetStringAsync(new Uri("/Administration/Till/registers/new", UriKind.Relative), _ct) })
        {
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    [Theory]
    [InlineData(Roles.SalesEmployee)]
    [InlineData(Roles.InventoryOfficer)]
    public async Task Staff_without_settings_business_are_refused(string role)
    {
        using var client = await SignedInAsync(role);

        var response = await client.GetAsync(new Uri("/Administration/Till", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }
}
