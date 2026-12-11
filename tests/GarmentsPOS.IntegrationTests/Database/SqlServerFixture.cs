using Testcontainers.MsSql;

namespace GarmentsPOS.IntegrationTests.Database;

/// <summary>
/// Starts one throw-away SQL Server 2022 container for the test collection.
/// When Docker is unavailable the tests are skipped locally, but on CI (CI=true) they fail,
/// so the pipeline always exercises the real database engine.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private MsSqlContainer? _container;

    public string? ConnectionString { get; private set; }

    public string? UnavailableReason { get; private set; }

    public async ValueTask InitializeAsync()
    {
        try
        {
            _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
            await _container.StartAsync();
            ConnectionString = _container.GetConnectionString();
        }
#pragma warning disable CA1031 // Any failure to start Docker means "SQL Server unavailable" for these tests.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            UnavailableReason = $"SQL Server container could not start: {ex.GetType().Name}: {ex.Message}";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    /// <summary>Returns the connection string, or skips (locally) / fails (CI) the calling test.</summary>
    public string RequireConnectionString()
    {
        if (ConnectionString is not null)
        {
            return ConnectionString;
        }

        if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Fail(UnavailableReason ?? "SQL Server unavailable on CI.");
        }

        Assert.Skip(UnavailableReason ?? "SQL Server unavailable.");
        return string.Empty; // unreachable: Assert.Skip throws
    }
}

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SQL Server";
}
