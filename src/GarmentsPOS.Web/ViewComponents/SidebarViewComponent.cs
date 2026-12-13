using GarmentsPOS.Web.Navigation;
using Microsoft.AspNetCore.Mvc;

namespace GarmentsPOS.Web.ViewComponents;

public sealed class SidebarViewComponent : ViewComponent
{
    public IViewComponentResult Invoke()
    {
        var area = RouteData.Values["area"] as string;
        var controller = RouteData.Values["controller"] as string;
        var action = RouteData.Values["action"] as string;
        var groups = NavigationMenu.For(UserClaimsPrincipal);
        return View(new SidebarViewModel(groups, area, controller, action));
    }
}

/// <summary>
/// The current page's menu item: the one for its exact action; for pages without their own item (e.g. a detail
/// page), the first item of the same controller. Several items can share a controller (Stock, Low stock …).
/// </summary>
public sealed record SidebarViewModel(
    IReadOnlyList<IGrouping<string, (NavItem Item, string Title)>> Groups,
    string? CurrentArea,
    string? CurrentController,
    string? CurrentAction = null)
{
    public bool IsActive(NavItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!SameController(item))
        {
            return false;
        }

        var siblings = Groups.SelectMany(g => g).Select(x => x.Item).Where(SameController).ToList();
        var exact = siblings.FirstOrDefault(i => string.Equals(i.Action, CurrentAction, StringComparison.OrdinalIgnoreCase));
        return ReferenceEquals(item, exact ?? siblings[0]);
    }

    private bool SameController(NavItem item) =>
        string.Equals(item.Area, CurrentArea, StringComparison.OrdinalIgnoreCase)
        && string.Equals(item.Controller, CurrentController, StringComparison.OrdinalIgnoreCase);
}
