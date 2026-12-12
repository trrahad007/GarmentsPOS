using GarmentsPOS.Web.Middleware;
using GarmentsPOS.Web.Navigation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Web.Controllers;

/// <summary>
/// Entry point after sign-in (redirects each user to their own dashboard), plus the error and status pages.
/// </summary>
public sealed class HomeController : Controller
{
    [HttpGet]
    [Authorize]
    public IActionResult Index()
    {
        var home = NavigationMenu.HomeFor(User);
        return home is null
            ? View() // signed in, but no role yet
            : RedirectToAction(home.Action, home.Controller, new { area = home.Area });
    }

    /// <summary>Re-executed by the exception handler for browser requests (also for failed POSTs, so no antiforgery check).</summary>
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        var exception = HttpContext.Features.Get<IExceptionHandlerFeature>()?.Error;
        var isConflict = exception is DbUpdateConcurrencyException;
        Response.StatusCode = isConflict ? StatusCodes.Status409Conflict : StatusCodes.Status500InternalServerError;
        return View(new ErrorViewModel(HttpContext.TraceIdentifier, isConflict));
    }

    /// <summary>
    /// Re-executed for empty error responses (400, 404, 403 …). It also runs for failed POSTs (e.g. an expired
    /// antiforgery token), so it must not validate antiforgery itself. Scripts get a problem response instead of HTML.
    /// </summary>
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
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
