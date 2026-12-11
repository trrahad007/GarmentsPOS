using System.Text.RegularExpressions;

namespace GarmentsPOS.Web.Middleware;

/// <summary>
/// Gives every request a correlation ID (taken from a well-formed <c>X-Correlation-ID</c> header, otherwise new),
/// stores it as <see cref="HttpContext.TraceIdentifier"/>, returns it in the response header and adds it to
/// every log entry of the request. Error pages and audit rows show the same ID.
/// </summary>
internal sealed partial class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-ID";

    [GeneratedRegex("^[A-Za-z0-9._-]{8,64}$")]
    private static partial Regex ValidId();

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[HeaderName].ToString();
        var correlationId = ValidId().IsMatch(incoming) ? incoming : Guid.NewGuid().ToString("N");

        context.TraceIdentifier = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await next(context);
        }
    }
}
