using System.Security.Claims;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Navigation;

namespace GarmentsPOS.UnitTests.Web;

public sealed class NavigationMenuTests
{
    [Fact]
    public void Users_see_only_items_they_hold_permissions_for()
    {
        var groups = NavigationMenu.For(Principal(Roles.SalesEmployee));

        var items = groups.SelectMany(g => g).ToList();
        var (item, title) = Assert.Single(items); // sales staff may view the catalog, but the setup link needs catalog.manage
        Assert.Equal("Sales", item.Area);
        Assert.Equal("Dashboard", title);
    }

    [Fact]
    public void Clashing_titles_become_distinct_for_users_with_several_roles()
    {
        var titles = NavigationMenu.For(Principal(Roles.Admin, Roles.Manager))
            .Single(g => g.Key == NavigationMenu.Overview).Select(x => x.Title).ToList();

        Assert.Equal(["Admin dashboard", "Manager dashboard"], titles);
    }

    [Fact]
    public void Home_is_the_first_dashboard_the_user_may_open()
    {
        Assert.Equal("Admin", NavigationMenu.HomeFor(Principal(Roles.Manager, Roles.Admin))?.Area);
        Assert.Equal("Supplier", NavigationMenu.HomeFor(Principal(Roles.Supplier))?.Area);
        Assert.Null(NavigationMenu.HomeFor(Principal()));
    }

    [Fact]
    public void Every_menu_item_uses_a_known_permission()
    {
        Assert.All(NavigationMenu.Items, i => Assert.True(Permissions.IsKnown(i.Permission), i.Title));
    }

    private static ClaimsPrincipal Principal(params string[] roles) =>
        new(new ClaimsIdentity(
            RolePermissionMap.For(roles).Select(p => new Claim(AppClaimTypes.Permission, p)),
            "Test"));
}
