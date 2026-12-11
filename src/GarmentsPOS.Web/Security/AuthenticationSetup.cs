using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace GarmentsPOS.Web.Security;

/// <summary>Sign-in cookie settings (docs/PROJECT_ARCHITECTURE.md §5, docs/ROLE_PERMISSIONS.md §5).</summary>
internal static class AuthenticationSetup
{
    public const string CookieName = "GarmentsPOS.Auth";

    public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(8);

    public static IServiceCollection AddGarmentsAuthentication(this IServiceCollection services, IHostEnvironment environment)
    {
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = CookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            // Always Secure in real deployments; tests and local HTTP profiles follow the request scheme.
            options.Cookie.SecurePolicy = environment.IsProduction() || environment.IsStaging()
                ? CookieSecurePolicy.Always
                : CookieSecurePolicy.SameAsRequest;

            options.ExpireTimeSpan = SessionLifetime;
            options.SlidingExpiration = true;

            options.LoginPath = "/Account/Login";
            options.LogoutPath = "/Account/Logout";
            options.AccessDeniedPath = "/Account/AccessDenied";
            options.ReturnUrlParameter = "returnUrl";

            // AJAX/JSON callers (POS) get status codes instead of an HTML redirect.
            options.Events = new CookieAuthenticationEvents
            {
                OnRedirectToLogin = context => RespondOrRedirect(context, StatusCodes.Status401Unauthorized),
                OnRedirectToAccessDenied = context => RespondOrRedirect(context, StatusCodes.Status403Forbidden),
            };
        });

        services.AddAuthorization();

        return services;
    }

    private static Task RespondOrRedirect(RedirectContext<CookieAuthenticationOptions> context, int statusCode)
    {
        if (IsApiRequest(context.Request))
        {
            context.Response.StatusCode = statusCode;
        }
        else
        {
            context.Response.Redirect(context.RedirectUri);
        }

        return Task.CompletedTask;
    }

    private static bool IsApiRequest(HttpRequest request) =>
        string.Equals(request.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.Ordinal)
        || request.Headers.Accept.Any(a => a is not null && a.Contains("application/json", StringComparison.OrdinalIgnoreCase));
}
