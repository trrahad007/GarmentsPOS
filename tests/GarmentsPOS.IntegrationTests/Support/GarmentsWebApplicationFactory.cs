using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GarmentsPOS.IntegrationTests.Support;

/// <summary>
/// Hosts the app in the "Testing" environment, so neither appsettings.Development.json nor the developer's
/// User Secrets are loaded: tests can never migrate or seed a developer's real database.
/// </summary>
public sealed class GarmentsWebApplicationFactory : WebApplicationFactory<Program>
{
    public const string EnvironmentName = "Testing";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment(EnvironmentName);
    }
}
