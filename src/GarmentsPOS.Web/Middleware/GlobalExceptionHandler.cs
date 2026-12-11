using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Web.Middleware;

/// <summary>
/// Last line of defence for unexpected exceptions. Every exception is logged once with the correlation ID.
/// Scripts (JSON/AJAX callers) get an RFC 7807 problem response; browsers fall through to the friendly error page.
/// Nothing about the exception itself is ever sent to the client.
/// </summary>
internal sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger, IProblemDetailsService problemDetails)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var isConflict = exception is DbUpdateConcurrencyException;
        if (isConflict)
        {
            logger.LogWarning(exception, "Concurrency conflict on {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            logger.LogError(exception, "Unhandled exception on {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }

        httpContext.Response.StatusCode = isConflict ? StatusCodes.Status409Conflict : StatusCodes.Status500InternalServerError;

        if (!RequestKinds.IsApiRequest(httpContext.Request))
        {
            return false; // the exception handler middleware re-executes /Home/Error
        }

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = httpContext.Response.StatusCode,
                Title = isConflict ? "The record was changed by someone else." : "Something went wrong.",
                Detail = isConflict ? "Reload the record and try again." : "The error has been logged. Quote the correlation ID if you contact support.",
            },
        });
    }
}

internal static class RequestKinds
{
    /// <summary>True for script callers (JSON accept header or XMLHttpRequest), which expect status codes, not HTML.</summary>
    public static bool IsApiRequest(HttpRequest request) =>
        string.Equals(request.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.Ordinal)
        || request.Headers.Accept.Any(a => a is not null && a.Contains("application/json", StringComparison.OrdinalIgnoreCase));
}
