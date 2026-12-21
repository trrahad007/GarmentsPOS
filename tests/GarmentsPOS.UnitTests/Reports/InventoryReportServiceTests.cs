using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.UnitTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Reports;

/// <summary>Inventory report (RPT-04): permission and range checks; figures are covered by the page tests.</summary>
public sealed class InventoryReportServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private InventoryReportService Reports => _host.Scope.ServiceProvider.GetRequiredService<InventoryReportService>();

    [Fact]
    public async Task It_needs_reports_inventory_and_a_sensible_range()
    {
        Assert.Equal("report.forbidden", (await Reports.GetAsync(new InventoryReportQuery(), _ct)).Errors[0].Code);

        _host.User.Permissions.Add(Permissions.Reports.Inventory);
        Assert.Equal("report.range", (await Reports.GetAsync(new InventoryReportQuery(DateRangePreset.Custom, new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 1)), _ct)).Errors[0].Code);

        var empty = (await Reports.GetAsync(new InventoryReportQuery(), _ct)).Value;
        Assert.Equal((0, 0m, 0, 0), (empty.Units, empty.CostValue, empty.SlowMoverItems, empty.RejectionsWaiting));
        Assert.Equal(new DateOnly(2026, 11, 12), empty.Range.From); // last 30 days up to 11 Dec
    }
}
