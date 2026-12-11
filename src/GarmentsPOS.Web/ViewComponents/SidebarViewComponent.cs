using GarmentsPOS.Web.Navigation;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.ViewComponents;

public sealed class SidebarViewComponent : ViewComponent
{
    public IViewComponentResult Invoke()
    {
        var area = RouteData.Values["area"] as string;
        var controller = RouteData.Values["controller"] as string;
        var groups = NavigationMenu.For(UserClaimsPrincipal);
        return View(new SidebarViewModel(groups, area, controller));
    }
}

public sealed record SidebarViewModel(
    IReadOnlyList<IGrouping<string, (NavItem Item, string Title)>> Groups,
    string? CurrentArea,
    string? CurrentController)
{
    public bool IsActive(NavItem item) =>
        string.Equals(item.Area, CurrentArea, StringComparison.OrdinalIgnoreCase)
        && string.Equals(item.Controller, CurrentController, StringComparison.OrdinalIgnoreCase);
}
