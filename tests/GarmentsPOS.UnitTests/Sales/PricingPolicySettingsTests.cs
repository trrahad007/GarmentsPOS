using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.UnitTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Sales;

/// <summary>The VAT rate and discount limit come from settings, with safe defaults.</summary>
public sealed class PricingPolicySettingsTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private AppSettings Settings => _host.Scope.ServiceProvider.GetRequiredService<AppSettings>();

    [Fact]
    public async Task Without_settings_the_rate_is_zero_and_the_limit_ten_percent()
    {
        var policy = await Settings.GetPricingPolicyAsync(_ct);

        Assert.Equal((0m, 10m), (policy.VatRatePercent, policy.MaxDiscountPercent));
    }

    [Fact]
    public async Task Saved_settings_are_used()
    {
        _host.Db.Settings.AddRange(
            new Setting { Key = AppSettings.VatRatePercent, Value = "7.5" },
            new Setting { Key = AppSettings.MaxDiscountPercent, Value = "15" });
        await _host.Db.SaveChangesAsync(_ct);

        var policy = await Settings.GetPricingPolicyAsync(_ct);

        Assert.Equal((7.5m, 15m), (policy.VatRatePercent, policy.MaxDiscountPercent));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("101")]
    [InlineData("fifteen")]
    [InlineData("7,5")]
    public async Task Unreadable_or_out_of_range_settings_fall_back_to_the_defaults(string value)
    {
        _host.Db.Settings.AddRange(
            new Setting { Key = AppSettings.VatRatePercent, Value = value },
            new Setting { Key = AppSettings.MaxDiscountPercent, Value = value });
        await _host.Db.SaveChangesAsync(_ct);

        var policy = await Settings.GetPricingPolicyAsync(_ct);

        Assert.Equal((0m, 10m), (policy.VatRatePercent, policy.MaxDiscountPercent));
    }
}
