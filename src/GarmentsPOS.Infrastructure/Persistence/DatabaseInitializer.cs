using GarmentsPOS.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.Infrastructure.Persistence;

/// <summary>Applies pending migrations and runs the idempotent seeders. Used at start-up in Development.</summary>
public static class DatabaseInitializer
{
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);

        await scope.ServiceProvider.GetRequiredService<RoleSeeder>().SeedAsync().ConfigureAwait(false);
    }
}
