using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.Infrastructure.Persistence.Interceptors;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.UnitTests.Support;

/// <summary>
/// The real <see cref="AppDbContext"/> model plus test entities, on an in-memory SQLite database.
/// Good for conventions, filters and the interceptor; NOT for concurrency or SQL Server specifics
/// (those are covered by the SQL Server integration tests).
/// </summary>
internal sealed class SqliteTestDatabase : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public SqliteTestDatabase()
    {
        _connection.Open();
        using var context = CreateContext();
        context.Database.EnsureCreated();
    }

    public FakeClock Clock { get; } = new(new DateTime(2026, 12, 11, 6, 0, 0, DateTimeKind.Utc));

    public FakeCurrentUser User { get; } = new();

    public FakeRequestContext Request { get; } = new();

    public TestAppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<TestAppDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(Clock, User, Request))
            .Options;
        return new TestAppDbContext(options);
    }

    public SqliteConnection Connection => _connection;

    public void Dispose() => _connection.Dispose();
}

internal sealed class TestAppDbContext(DbContextOptions<TestAppDbContext> options) : AppDbContext(options)
{
    public DbSet<TestProduct> TestProducts => Set<TestProduct>();

    public DbSet<TestPayment> TestPayments => Set<TestPayment>();

    public DbSet<TestNote> Notes => Set<TestNote>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TestProduct>(b =>
        {
            b.Property(p => p.Name).HasMaxLength(100);
        });
        modelBuilder.Entity<TestPayment>();
        modelBuilder.Entity<TestNote>(b => b.Property(n => n.Text).HasMaxLength(100));

        base.OnModelCreating(modelBuilder);
    }
}
