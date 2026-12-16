using GarmentsPOS.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Authorization;

/// <summary>
/// Authorization is deny-by-default: every endpoint requires a signed-in user unless it is marked
/// <c>[AllowAnonymous]</c>. Each permission is a policy of the same name, and each MVC area is
/// additionally restricted to the roles that work in it (defence in depth).
/// </summary>
internal static class AuthorizationSetup
{
    public static IServiceCollection AddGarmentsAuthorization(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPermissionPolicies();

        return services;
    }

    public static void AddAreaGuards(this MvcOptions options) =>
        options.Conventions.Add(new AreaAuthorizationConvention());

    private static AuthorizationBuilder AddPermissionPolicies(this AuthorizationBuilder builder)
    {
        foreach (var permission in Permissions.All)
        {
            builder.AddPolicy(permission, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(AppClaimTypes.Permission, permission));
        }

        foreach (var (name, anyOf) in AnyPermissionPolicies.All)
        {
            builder.AddPolicy(name, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(AppClaimTypes.Permission, anyOf));
        }

        return builder;
    }
}
