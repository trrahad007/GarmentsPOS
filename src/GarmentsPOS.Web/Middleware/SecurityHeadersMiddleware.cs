namespace GarmentsPOS.Web.Middleware;

/// <summary>
/// Adds browser security headers to every response. The Content Security Policy allows only this site's own
/// scripts, styles, fonts and images (all assets are self-hosted). In Development it is report-only so the
/// developer exception page, which uses inline code, keeps working while violations still show in the console.
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment)
{
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; " +
        "connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    private readonly string _cspHeader = environment.IsDevelopment()
        ? "Content-Security-Policy-Report-Only"
        : "Content-Security-Policy";

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers[_cspHeader] = ContentSecurityPolicy;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["Permissions-Policy"] = "camera=(self), microphone=(), geolocation=(), payment=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            return Task.CompletedTask;
        });

        return next(context);
    }
}
