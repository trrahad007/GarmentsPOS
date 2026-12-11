using GarmentsPOS.Application.Features.Dashboards;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.Application;

/// <summary>Registers Application-layer services. Feature services are added here as modules are built.</summary>
public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<DashboardService>();
        return services;
    }
}
