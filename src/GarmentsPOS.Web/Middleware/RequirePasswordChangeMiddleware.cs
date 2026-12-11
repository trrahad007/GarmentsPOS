using GarmentsPOS.Application.Security;
using Microsoft.AspNetCore.Authorization;

namespace GarmentsPOS.Web.Middleware;

/// <summary>
/// While a user's password change is required, every page except the change-password page, sign-out and
/// public endpoints (static files, health) redirects to the change-password page. Non-GET requests get 403.
/// </summary>
internal sealed class RequirePasswordChangeMiddleware(RequestDelegate next)
{
    private static readonly PathString ChangePasswordPath = "/Account/ChangePassword";
    private static readonly PathString LogoutPath = "/Account/Logout";

    public Task InvokeAsync(HttpContext context)
    {
        if (!MustChangePassword(context) || IsExempt(context))
        {
            return next(context);
        }

        if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
        {
            var returnUrl = context.Request.PathBase + context.Request.Path + context.Request.QueryString;
            context.Response.Redirect($"{ChangePasswordPath}?returnUrl={Uri.EscapeDataString(returnUrl)}");
        }
        else
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
        }

        return Task.CompletedTask;
    }

    private static bool MustChangePassword(HttpContext context) =>
        context.User.Identity?.IsAuthenticated == true
        && context.User.HasClaim(AppClaimTypes.MustChangePassword, "true");

    private static bool IsExempt(HttpContext context) =>
        context.Request.Path.StartsWithSegments(ChangePasswordPath, StringComparison.OrdinalIgnoreCase)
        || context.Request.Path.StartsWithSegments(LogoutPath, StringComparison.OrdinalIgnoreCase)
        || context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null;
}
