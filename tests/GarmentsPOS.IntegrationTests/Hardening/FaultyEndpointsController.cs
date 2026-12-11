using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Hardening;

/// <summary>Test-only endpoints that fail on purpose, to exercise the real error pipeline.</summary>
[AllowAnonymous]
[Route("test-faults")]
public sealed class FaultyEndpointsController : Controller
{
    public const string SecretMessage = "secret-internal-detail-12345";

    [HttpGet("boom")]
    public IActionResult Boom() => throw new InvalidOperationException(SecretMessage);

    [HttpGet("conflict")]
    public IActionResult ThrowConflict() => throw new DbUpdateConcurrencyException(SecretMessage);
}

/// <summary>The SQLite web app plus <see cref="FaultyEndpointsController"/>.</summary>
public sealed class FaultyAppFactory : Support.SqliteWebApplicationFactory
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        Microsoft.AspNetCore.TestHost.WebHostBuilderExtensions.ConfigureTestServices(builder, services =>
            Microsoft.Extensions.DependencyInjection.MvcCoreMvcBuilderExtensions.AddApplicationPart(
                Microsoft.Extensions.DependencyInjection.MvcServiceCollectionExtensions.AddControllersWithViews(services),
                typeof(FaultyEndpointsController).Assembly));
    }
}
