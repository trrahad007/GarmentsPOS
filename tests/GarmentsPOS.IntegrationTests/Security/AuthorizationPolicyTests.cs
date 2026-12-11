using System.Net;
using System.Security.Claims;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GarmentsPOS.IntegrationTests.Security;

public sealed class AuthorizationPolicyTests(GarmentsWebApplicationFactory factory)
    : IClassFixture<GarmentsWebApplicationFactory>
{
    private IAuthorizationService Authorization => factory.Services.GetRequiredService<IAuthorizationService>();

    public static TheoryData<string> AllPermissions => new(Permissions.All);

    [Theory]
    [MemberData(nameof(AllPermissions))]
    public async Task Each_permission_policy_admits_only_holders_of_that_permission(string permission)
    {
        var holder = Principal(permission);
        var otherPermission = Principal(Permissions.All.First(p => p != permission));
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        Assert.True((await Authorization.AuthorizeAsync(holder, null, permission)).Succeeded);
        Assert.False((await Authorization.AuthorizeAsync(otherPermission, null, permission)).Succeeded);
        Assert.False((await Authorization.AuthorizeAsync(anonymous, null, permission)).Succeeded);
    }

    [Fact]
    public void Endpoints_require_a_signed_in_user_by_default()
    {
        var fallback = factory.Services.GetRequiredService<IOptions<AuthorizationOptions>>().Value.FallbackPolicy;

        Assert.NotNull(fallback);
        Assert.Contains(fallback.Requirements, r => r is Microsoft.AspNetCore.Authorization.Infrastructure.DenyAnonymousAuthorizationRequirement);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/css/tokens.css")]
    [InlineData("/fonts/inter/inter-latin-wght-normal.woff2")]
    [InlineData("/Account/Login")]
    [InlineData("/Account/AccessDenied")]
    public async Task Public_endpoints_stay_reachable_without_signing_in(string path)
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static ClaimsPrincipal Principal(string permission) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "u1"), new Claim(AppClaimTypes.Permission, permission)], "Test"));
}
