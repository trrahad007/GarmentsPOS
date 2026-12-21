using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.UnitTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Reports;

/// <summary>Employee sales report (RPT-05): permission, range and profit visibility; figures are covered by the page tests.</summary>
public sealed class EmployeeSalesReportServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private EmployeeSalesReportService Reports => _host.Scope.ServiceProvider.GetRequiredService<EmployeeSalesReportService>();

    [Fact]
    public async Task It_needs_reports_employees_a_sensible_range_and_profit_rights_for_profit()
    {
        Assert.Equal("report.forbidden", (await Reports.GetAsync(new EmployeeSalesReportQuery(), _ct)).Errors[0].Code);

        _host.User.Permissions.Add(Permissions.Reports.Employees);
        Assert.Equal("report.range", (await Reports.GetAsync(new EmployeeSalesReportQuery(DateRangePreset.Custom, new DateOnly(2026, 12, 10), null), _ct)).Errors[0].Code);

        var report = (await Reports.GetAsync(new EmployeeSalesReportQuery(), _ct)).Value;
        Assert.False(report.ShowsProfit);
        Assert.Null(report.GrossProfit);
        Assert.False(report.HasActivity);

        _host.User.Permissions.Add(Permissions.Reports.Profit);
        Assert.True((await Reports.GetAsync(new EmployeeSalesReportQuery(), _ct)).Value.ShowsProfit);
    }
}
