using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Controllers;

/// <summary>
/// Temporary entry point for the foundation build. Once sign-in exists (FND-06) this
/// controller redirects each user to their role's dashboard.
/// </summary>
[AllowAnonymous]
public sealed class HomeController : Controller
{
    [HttpGet]
    public IActionResult Index() => View();

    [HttpGet]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() =>
        View(Activity.Current?.Id ?? HttpContext.TraceIdentifier);
}
