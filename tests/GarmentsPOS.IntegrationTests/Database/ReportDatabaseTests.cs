using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.IntegrationTests.Database;

/// <summary>Report queries translate and run on real SQL Server.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class ReportDatabaseTests(SqlServerFixture sqlServer)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Profit_and_loss_runs_on_SQL_Server()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "profitloss", new AmbientUser());
        await provider.InitializeDatabaseAsync("GarmentsDev2026", _ct); // demo data: stock, so the queries have rows to read
        AmbientUser.Current = new StaffUser("manager", 0, RolePermissionMap.For(Roles.Manager).ToHashSet(StringComparer.Ordinal));
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<ProfitAndLossService>().GetAsync(new ProfitAndLossQuery(DateRangePreset.Last30Days), _ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(result.Value.NetProfit, result.Value.Days.Sum(d => d.NetProfit));
        AmbientUser.Current = null;
    }

    [Fact]
    public async Task Purchasing_report_runs_on_SQL_Server()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "purchasingreport", new AmbientUser());
        await provider.InitializeDatabaseAsync("GarmentsDev2026", _ct);
        AmbientUser.Current = new StaffUser("manager", 0, RolePermissionMap.For(Roles.Manager).ToHashSet(StringComparer.Ordinal));
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<PurchasingReportService>().GetAsync(new PurchasingReportQuery(DateRangePreset.Last30Days), _ct);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.ShowsMoneyOwed);
        AmbientUser.Current = null;
    }

    [Fact]
    public async Task Inventory_report_runs_on_SQL_Server()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "inventoryreport", new AmbientUser());
        await provider.InitializeDatabaseAsync("GarmentsDev2026", _ct);
        AmbientUser.Current = new StaffUser("manager", 0, RolePermissionMap.For(Roles.Manager).ToHashSet(StringComparer.Ordinal));
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<InventoryReportService>().GetAsync(new InventoryReportQuery(DateRangePreset.Last30Days), _ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(result.Value.ByWarehouse.Sum(w => w.Units), result.Value.ByCategory.Sum(c => c.Units));
        AmbientUser.Current = null;
    }

    [Fact]
    public async Task Employee_sales_report_runs_on_SQL_Server()
    {
        await using var provider = SqlServerServices.Build(sqlServer.RequireConnectionString(), "employeereport", new AmbientUser());
        await provider.InitializeDatabaseAsync("GarmentsDev2026", _ct);
        AmbientUser.Current = new StaffUser("manager", 0, RolePermissionMap.For(Roles.Manager).ToHashSet(StringComparer.Ordinal));
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<EmployeeSalesReportService>().GetAsync(new EmployeeSalesReportQuery(DateRangePreset.Last30Days), _ct);

        Assert.True(result.IsSuccess);
        AmbientUser.Current = null;
    }
}
