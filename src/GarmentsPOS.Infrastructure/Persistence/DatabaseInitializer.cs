using GarmentsPOS.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.Infrastructure.Persistence;

/// <summary>Applies pending migrations and runs the idempotent seeders. Used at start-up in Development.</summary>
public static class DatabaseInitializer
{
    /// <param name="services">Root service provider.</param>
    /// <param name="developmentSeedPassword">When set, demo staff, suppliers and accounts are seeded with this password.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    public static async Task InitializeDatabaseAsync(
        this IServiceProvider services, string? developmentSeedPassword = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);

        await scope.ServiceProvider.GetRequiredService<RoleSeeder>().SeedAsync().ConfigureAwait(false);
        await scope.ServiceProvider.GetRequiredService<ReferenceDataSeeder>().SeedAsync(cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(developmentSeedPassword))
        {
            await scope.ServiceProvider.GetRequiredService<DevelopmentDataSeeder>()
                .SeedAsync(developmentSeedPassword, cancellationToken).ConfigureAwait(false);
        }
    }
}
