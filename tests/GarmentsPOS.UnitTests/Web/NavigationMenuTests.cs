using System.Security.Claims;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Authorization;
using GarmentsPOS.Web.Navigation;

namespace GarmentsPOS.UnitTests.Web;

public sealed class NavigationMenuTests
{
    [Fact]
    public void Users_see_only_items_they_hold_permissions_for()
    {
        var groups = NavigationMenu.For(Principal(Roles.SalesEmployee));

        // Sales staff may look products up, but the setup link needs catalog.manage.
        var items = groups.SelectMany(g => g).Select(x => (x.Item.Area, x.Item.Controller, x.Title)).ToList();
        Assert.Equal([("Sales", "Dashboard", "Dashboard"), ("Sales", "Pos", "Point of sale"), ("Sales", "Register", "Cash register"), ("Sales", "Invoices", "Invoices"), ("Sales", "Returns", "Returns"), ("Sales", "Exchanges", "Exchange"), ("Catalog", "Products", "Products"), ("People", "Customers", "Customers"), ("Reports", "Sales", "Sales report")], items);
        Assert.DoesNotContain(NavigationMenu.For(Principal(Roles.Supplier)).SelectMany(g => g), x => x.Item.Area == "Catalog");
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
    public void Every_menu_item_uses_a_known_permission_or_any_of_policy()
    {
        Assert.All(NavigationMenu.Items, i => Assert.True(
            Permissions.IsKnown(i.Permission)
            || (AnyPermissionPolicies.All.TryGetValue(i.Permission, out var anyOf) && anyOf.All(Permissions.IsKnown)), i.Title));
    }

    [Fact]
    public void Invoices_show_for_anyone_who_sees_own_or_all_sales()
    {
        static bool SeesInvoices(params string[] roles) =>
            NavigationMenu.For(Principal(roles)).SelectMany(g => g).Any(x => x.Item.Controller == "Invoices");

        Assert.True(SeesInvoices(Roles.SalesEmployee)); // sales.view.own
        Assert.True(SeesInvoices(Roles.Admin)); // sales.view.all
        Assert.True(SeesInvoices(Roles.Manager));
        Assert.False(SeesInvoices(Roles.InventoryOfficer));
        Assert.False(SeesInvoices(Roles.Supplier));
    }

    private static ClaimsPrincipal Principal(params string[] roles) =>
        new(new ClaimsIdentity(
            RolePermissionMap.For(roles).Select(p => new Claim(AppClaimTypes.Permission, p)),
            "Test"));
}
