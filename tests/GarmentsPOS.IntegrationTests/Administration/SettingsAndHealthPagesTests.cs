using System.Net;
using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.IntegrationTests.Administration;

/// <summary>Settings and health check pages (SYS-03). Own factory: the health test deliberately breaks figures.</summary>
public sealed class SettingsAndHealthPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"set{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }

    [Fact]
    public async Task A_manager_changes_business_settings_and_every_feature_reads_them()
    {
        using var manager = await SignedInAsync(Roles.Manager);
        var page = await manager.GetStringAsync(new Uri("/Administration/Settings", UriKind.Relative), _ct);
        Assert.Contains("Shop details", page, StringComparison.Ordinal);
        Assert.DoesNotContain(" style=\"", page, StringComparison.OrdinalIgnoreCase);

        var response = await manager.SubmitAsync("/Administration/Settings", "/Administration/Settings", new Dictionary<string, string>
        {
            ["ShopName"] = "Rahad Fashion House",
            ["ShopAddress"] = "Road 11, Banani, Dhaka",
            ["ShopPhone"] = "",
            ["VatRatePercent"] = "7.5",
            ["MaxDiscountPercent"] = "15",
            ["RegisterVarianceThreshold"] = "250",
            ["ReturnWindowDays"] = "10",
            ["ReturnAutoApproveLimit"] = "5000",
            ["CancelSameDayOnly"] = "false",
            ["BlockPurchaseOrderSelfApproval"] = "true",
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<AppSettings>();
        var pricing = await settings.GetPricingPolicyAsync(_ct);
        Assert.Equal((7.5m, 15m), (pricing.VatRatePercent, pricing.MaxDiscountPercent));
        Assert.Equal((10, 5000m), await settings.GetReturnPolicyAsync(_ct));
        Assert.Equal(250m, await settings.GetRegisterVarianceThresholdAsync(_ct));
        Assert.True(await settings.GetBoolAsync(AppSettings.BlockPurchaseOrderSelfApproval, false, _ct));
        var shop = await settings.GetShopProfileAsync(_ct);
        Assert.Equal(("Rahad Fashion House", "Road 11, Banani, Dhaka", null), (shop.Name, shop.Address, shop.Phone));
    }

    [Fact]
    public async Task Out_of_range_settings_are_refused_and_nothing_is_saved()
    {
        using var admin = await SignedInAsync(Roles.Admin);

        var response = await admin.SubmitAsync("/Administration/Settings", "/Administration/Settings", new Dictionary<string, string>
        {
            ["ShopName"] = "Shop", ["VatRatePercent"] = "7.555", ["MaxDiscountPercent"] = "10", ["RegisterVarianceThreshold"] = "100",
            ["ReturnWindowDays"] = "7", ["ReturnAutoApproveLimit"] = "3000",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("at most 2 decimals", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
        Assert.False(await factory.QueryAsync(db => db.Settings.AnyAsync(s => s.Key == AppSettings.VatRatePercent && s.Value == "7.555", _ct)));
    }

    [Fact]
    public async Task The_health_check_reports_figures_that_do_not_add_up()
    {
        var data = new SalesTestData(factory, _ct);
        var item = await data.ItemAsync(price: 400m, stock: 5);
        using var admin = await SignedInAsync(Roles.Admin);
        Assert.Contains("Everything adds up", await admin.GetStringAsync(new Uri("/Administration/Health", UriKind.Relative), _ct), StringComparison.Ordinal);

        // Simulate a write that bypassed StockService.
        await factory.QueryAsync(db => db.StockBalances.Where(b => b.VariantId == item.VariantId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.QuantityOnHand, b => b.QuantityOnHand + 2), _ct));

        var report = await admin.GetStringAsync(new Uri("/Administration/Health", UriKind.Relative), _ct);
        Assert.Contains("Some figures don't add up", report, StringComparison.Ordinal);
        Assert.Contains(item.Sku, report, StringComparison.Ordinal);
        Assert.DoesNotContain(" style=\"", report, StringComparison.OrdinalIgnoreCase);

        await factory.QueryAsync(db => db.StockBalances.Where(b => b.VariantId == item.VariantId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.QuantityOnHand, b => b.QuantityOnHand - 2), _ct));
    }

    [Theory]
    [InlineData(Roles.SalesEmployee, "/Administration/Settings")]
    [InlineData(Roles.InventoryOfficer, "/Administration/Settings")]
    [InlineData(Roles.Manager, "/Administration/Health")]
    public async Task Others_are_refused(string role, string path)
    {
        using var client = await SignedInAsync(role);

        var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }
}
