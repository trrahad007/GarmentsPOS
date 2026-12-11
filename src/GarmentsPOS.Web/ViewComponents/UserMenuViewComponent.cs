using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Security;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.ViewComponents;

/// <summary>The signed-in user's name, role and business date, shown in the sidebar footer and top bar.</summary>
public sealed class UserMenuViewComponent(IBusinessCalendar calendar) : ViewComponent
{
    public IViewComponentResult Invoke(string variant = "topbar")
    {
        var user = UserClaimsPrincipal;
        var fullName = user.FindFirst(AppClaimTypes.FullName)?.Value ?? user.Identity?.Name ?? "Signed-in user";
        var roles = Roles.All.Where(user.IsInRole).Select(Roles.DisplayName).ToList();
        var initials = string.Concat(fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(p => char.ToUpperInvariant(p[0])));
        var model = new UserMenuViewModel(fullName, user.Identity?.Name ?? string.Empty, roles.Count == 0 ? "No role" : string.Join(", ", roles), initials, calendar.Today);
        return View(variant == "sidebar" ? "Sidebar" : "Default", model);
    }
}

public sealed record UserMenuViewModel(string FullName, string UserName, string RoleName, string Initials, DateOnly Today);
