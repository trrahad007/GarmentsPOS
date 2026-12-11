using GarmentsPOS.Web.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Web.Controllers;

/// <summary>
/// Entry point after sign-in, plus the error and status pages. Once the role dashboards exist (UI-06)
/// <see cref="Index"/> redirects each user to their own dashboard.
/// </summary>
public sealed class HomeController : Controller
{
    [HttpGet]
    [Authorize]
    public IActionResult Index() => View();

    /// <summary>Re-executed by the exception handler for browser requests.</summary>
    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        var exception = HttpContext.Features.Get<IExceptionHandlerFeature>()?.Error;
        var isConflict = exception is DbUpdateConcurrencyException;
        Response.StatusCode = isConflict ? StatusCodes.Status409Conflict : StatusCodes.Status500InternalServerError;
        return View(new ErrorViewModel(HttpContext.TraceIdentifier, isConflict));
    }

    /// <summary>Re-executed for empty error responses (404, 403 …). Scripts get a problem response instead of HTML.</summary>
    [AllowAnonymous]
    [Route("Home/Status/{code:int}")]
    public IActionResult Status(int code)
    {
        if (RequestKinds.IsApiRequest(Request))
        {
            return Problem(statusCode: code);
        }

        Response.StatusCode = code;
        return View("Status", code);
    }
}

public sealed record ErrorViewModel(string CorrelationId, bool IsConflict);
