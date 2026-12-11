using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.Infrastructure.Persistence.Interceptors;
using GarmentsPOS.Infrastructure.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.Infrastructure;

/// <summary>Registers Infrastructure services (persistence, time; Identity and seeding follow in FND-04/FND-08).</summary>
public static class DependencyInjection
{
    /// <summary>Name of the connection string in configuration (User Secrets in development).</summary>
    public const string ConnectionStringName = "Default";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IClock, SystemClock>();
        var timeZone = BusinessCalendar.FindTimeZone(configuration["Business:TimeZone"]);
        services.AddSingleton<IBusinessCalendar>(sp => new BusinessCalendar(sp.GetRequiredService<IClock>(), timeZone));

        services.AddScoped<AuditSaveChangesInterceptor>();
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            // Without a connection string the model is still available (e.g. for `dotnet ef migrations add`);
            // any database access then fails with a clear "connection string not initialized" error.
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                options.UseSqlServer();
            }
            else
            {
                options.UseSqlServer(connectionString);
            }

            options.AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>());
        });
        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        return services;
    }
}
