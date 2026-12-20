using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Features.Administration;
using GarmentsPOS.Application.Security;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Administration;

/// <summary>Business settings and the health check (SYS-03).</summary>
public sealed class SettingsServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _host.User.Permissions.Add(Permissions.Administration.SettingsBusiness);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private SettingsService Settings => _host.Scope.ServiceProvider.GetRequiredService<SettingsService>();

    private AppSettings App => _host.Scope.ServiceProvider.GetRequiredService<AppSettings>();

    [Fact]
    public async Task Missing_settings_show_their_defaults()
    {
        var s = (await Settings.GetAsync(_ct))!;

        Assert.Equal(("GarmentsPOS", 0m, 10m, 100m, 7, 3000m, true, false),
            (s.ShopName, s.VatRatePercent, s.MaxDiscountPercent, s.RegisterVarianceThreshold, s.ReturnWindowDays, s.ReturnAutoApproveLimit, s.CancelSameDayOnly, s.BlockPurchaseOrderSelfApproval));
    }

    [Fact]
    public async Task Saved_settings_are_read_back_by_the_features_and_cleared_details_disappear()
    {
        var input = (await Settings.GetAsync(_ct))! with { ShopName = " Rahad Fashion ", ShopPhone = "02-9876543", VatRatePercent = 7.5m, ReturnWindowDays = 14 };
        Assert.True((await Settings.SaveAsync(input, _ct)).IsSuccess);

        Assert.Equal(7.5m, (await App.GetPricingPolicyAsync(_ct)).VatRatePercent);
        Assert.Equal(14, (await App.GetReturnPolicyAsync(_ct)).WindowDays);
        Assert.Equal(("Rahad Fashion", "02-9876543"), ((await App.GetShopProfileAsync(_ct)).Name, (await App.GetShopProfileAsync(_ct)).Phone));
        Assert.Equal("7.5", await _host.Db.Settings.Where(s => s.Key == AppSettings.VatRatePercent).Select(s => s.Value).SingleAsync(_ct)); // invariant culture

        Assert.True((await Settings.SaveAsync(input with { ShopPhone = "  " }, _ct)).IsSuccess);
        Assert.Null((await App.GetShopProfileAsync(_ct)).Phone);
    }

    [Theory]
    [InlineData(101, 10, 100, 7, 3000, "settings.percent")]
    [InlineData(7.555, 10, 100, 7, 3000, "settings.percent")]
    [InlineData(5, -1, 100, 7, 3000, "settings.percent")]
    [InlineData(5, 10, -1, 7, 3000, "settings.variance")]
    [InlineData(5, 10, 100, 400, 3000, "settings.return_window")]
    [InlineData(5, 10, 100, 7, 10.001, "settings.return_limit")]
    public async Task Out_of_range_values_are_refused(double vat, double discount, double variance, int window, double limit, string error)
    {
        var input = (await Settings.GetAsync(_ct))! with
        {
            VatRatePercent = (decimal)vat, MaxDiscountPercent = (decimal)discount, RegisterVarianceThreshold = (decimal)variance,
            ReturnWindowDays = window, ReturnAutoApproveLimit = (decimal)limit,
        };

        Assert.Equal(error, (await Settings.SaveAsync(input, _ct)).Errors[0].Code);
        Assert.Empty(await _host.Db.Settings.ToListAsync(_ct));
    }

    [Fact]
    public async Task A_shop_name_is_required()
    {
        Assert.Equal("settings.shop_name", (await Settings.SaveAsync((await Settings.GetAsync(_ct))! with { ShopName = " " }, _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task Without_the_permissions_nothing_is_read_or_changed()
    {
        var input = (await Settings.GetAsync(_ct))!;
        _host.User.Permissions.Clear();

        Assert.Null(await Settings.GetAsync(_ct));
        Assert.Equal("settings.not_allowed", (await Settings.SaveAsync(input, _ct)).Errors[0].Code);
        Assert.Null(await _host.Scope.ServiceProvider.GetRequiredService<HealthCheckService>().RunAsync(_ct));
    }

    [Fact]
    public async Task An_empty_shop_is_healthy()
    {
        _host.User.Permissions.Add(Permissions.Administration.SystemHealth);

        var report = (await _host.Scope.ServiceProvider.GetRequiredService<HealthCheckService>().RunAsync(_ct))!;

        Assert.True(report.IsHealthy);
        Assert.Equal(new DateTime(2026, 12, 11, 12, 0, 0), report.CheckedAtLocal);
    }
}
