using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.Infrastructure.Persistence.Interceptors;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Database;

/// <summary>Runs the real migrations and the audit interceptor against SQL Server 2022.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class DatabaseFoundationTests(SqlServerFixture sqlServer)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrations_apply_cleanly_and_a_setting_change_is_audited_in_SQL_Server()
    {
        var connectionString = CreateDatabase("foundation");

        await using (var context = CreateContext(connectionString))
        {
            await context.Database.MigrateAsync(_ct);
            Assert.Empty(await context.Database.GetPendingMigrationsAsync(_ct));

            context.Settings.Add(new Setting { Key = "Sales.MaxDiscountPercent", Value = "10" });
            await context.SaveChangesAsync(_ct);
        }

        await using var verify = CreateContext(connectionString);
        var setting = await verify.Settings.SingleAsync(_ct);
        Assert.Equal(DateTimeKind.Utc, setting.CreatedAt.Kind);
        Assert.Equal(Clock.Instant, setting.CreatedAt);

        var log = await verify.AuditLogs.SingleAsync(_ct);
        Assert.Equal(AuditAction.Create, log.Action);
        Assert.Equal(nameof(Setting), log.EntityName);
        Assert.Equal("Sales.MaxDiscountPercent", log.EntityId);

        // The enum is stored as text in SQL Server.
        var rawAction = await verify.Database
            .SqlQueryRaw<string>("SELECT TOP 1 [Action] AS [Value] FROM [AuditLogs]")
            .SingleAsync(_ct);
        Assert.Equal("Create", rawAction);
    }

    /// <summary>A connection string for a fresh, uniquely named database (created by the migration).</summary>
    private string CreateDatabase(string name) =>
        new SqlConnectionStringBuilder(sqlServer.RequireConnectionString())
        {
            InitialCatalog = $"GarmentsPOS_{name}_{Guid.NewGuid():N}",
        }.ConnectionString;

    private static AppDbContext CreateContext(string connectionString) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(connectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(new Clock(), new SystemUser(), new NoRequest()))
            .Options);

    private sealed class Clock : IClock
    {
        public static readonly DateTime Instant = new(2026, 12, 11, 6, 30, 0, 123, DateTimeKind.Utc);

        public DateTime UtcNow => Instant;
    }

    private sealed class SystemUser : ICurrentUser
    {
        public string? UserId => "integration-test";

        public string? UserName => "integration-test";
    }

    private sealed class NoRequest : IRequestContext
    {
        public string? IpAddress => null;

        public string? CorrelationId => null;
    }
}
