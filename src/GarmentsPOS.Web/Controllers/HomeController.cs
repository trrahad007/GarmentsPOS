using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.Controllers;

/// <summary>
/// Entry point after sign-in. Once the role dashboards exist (UI-06) <see cref="Index"/> redirects each user
/// to their own dashboard.
/// </summary>
public sealed class HomeController : Controller
{
    [HttpGet]
    [Authorize]
    public IActionResult Index() => View();

    [HttpGet]
    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() =>
        View(Activity.Current?.Id ?? HttpContext.TraceIdentifier);
}
