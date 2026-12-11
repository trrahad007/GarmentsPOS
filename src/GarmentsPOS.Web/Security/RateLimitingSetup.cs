using System.Threading.RateLimiting;

namespace GarmentsPOS.Web.Security;

/// <summary>Per-IP limit on sign-in attempts, complementing per-account lockout (stops spraying many accounts).</summary>
internal static class RateLimitingSetup
{
    public const string LoginPolicy = "login";

    public static IServiceCollection AddGarmentsRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var permitsPerMinute = configuration.GetValue("Security:LoginAttemptsPerMinute", 10);

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(LoginPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        });

        return services;
    }
}
