using GarmentsPOS.Application.Security;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.Infrastructure.Persistence.Interceptors;
using GarmentsPOS.Infrastructure.Seeding;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace GarmentsPOS.IntegrationTests.Support;

/// <summary>
/// The full web app in the Testing environment with its database replaced by in-memory SQLite,
/// so end-to-end flows (sign-in, pages, forms) run anywhere without Docker.
/// </summary>
public class SqliteWebApplicationFactory : WebApplicationFactory<Program>
{
    public const string Password = "Garments2026";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    /// <summary>A private folder for uploaded files, deleted with the factory.</summary>
    public string UploadsPath { get; } = Path.Combine(Path.GetTempPath(), $"garmentspos-uploads-{Guid.NewGuid():N}");

    /// <summary>The in-memory database's connection, so tests can count the SQL commands this app instance runs (QA-04).</summary>
    internal SqliteConnection Connection => _connection;

    /// <summary>Per-IP sign-in attempts allowed per minute (high by default so tests don't trip it).</summary>
    protected virtual int LoginAttemptsPerMinute => 1000;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _connection.Open();

        builder.UseEnvironment(GarmentsWebApplicationFactory.EnvironmentName);
        builder.UseSetting("FileStorage:RootPath", UploadsPath);
        builder.UseSetting("Security:LoginAttemptsPerMinute", LoginAttemptsPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>((sp, options) => options
                .UseSqlite(_connection)
                .AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>()));
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
        scope.ServiceProvider.GetRequiredService<RoleSeeder>().SeedAsync().GetAwaiter().GetResult();
        scope.ServiceProvider.GetRequiredService<ReferenceDataSeeder>().SeedAsync().GetAwaiter().GetResult();
        return host;
    }

    /// <summary>Creates a user with <see cref="Password"/> in the given role.</summary>
    public async Task<ApplicationUser> CreateUserAsync(string userName, string? role = Roles.Manager, Action<ApplicationUser>? configure = null)
    {
        await using var scope = Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = userName, Email = $"{userName}@shop.test", FullName = $"{userName} Test" };
        configure?.Invoke(user);

        var created = await users.CreateAsync(user, Password);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        if (role is not null)
        {
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        }
        return user;
    }

    public async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
            if (Directory.Exists(UploadsPath))
            {
                Directory.Delete(UploadsPath, recursive: true);
            }
        }
    }
}
