using GarmentsPOS.Application.Security;

namespace GarmentsPOS.UnitTests.Security;

/// <summary>Locks the role → permission matrix from docs/ROLE_PERMISSIONS.md §3.</summary>
public sealed class RolePermissionMapTests
{
    [Fact]
    public void Permission_codes_are_unique_and_well_formed()
    {
        Assert.NotEmpty(Permissions.All);
        Assert.Equal(Permissions.All.Count, Permissions.All.Distinct(StringComparer.Ordinal).Count());
        Assert.All(Permissions.All, p => Assert.Matches("^[a-z]+(\\.[a-z]+)+$", p));
    }

    [Fact]
    public void Every_permission_is_held_by_at_least_one_role()
    {
        var granted = RolePermissionMap.For(Roles.All);

        Assert.Empty(Permissions.All.Except(granted));
    }

    [Fact]
    public void Roles_only_hold_known_permissions()
    {
        Assert.All(Roles.All, role => Assert.All(RolePermissionMap.For(role), p => Assert.True(Permissions.IsKnown(p), p)));
    }

    [Theory]
    [InlineData(Roles.Admin, Permissions.Dashboards.Admin)]
    [InlineData(Roles.Manager, Permissions.Dashboards.Manager)]
    [InlineData(Roles.SalesEmployee, Permissions.Dashboards.Sales)]
    [InlineData(Roles.InventoryOfficer, Permissions.Dashboards.Inventory)]
    [InlineData(Roles.Supplier, Permissions.Dashboards.Supplier)]
    public void Each_role_has_exactly_its_own_dashboard(string role, string dashboard)
    {
        var dashboards = RolePermissionMap.For(role).Where(p => p.StartsWith("dashboard.", StringComparison.Ordinal));

        Assert.Equal([dashboard], dashboards);
    }

    [Theory]
    // Only Admin manages users and security settings.
    [InlineData(Permissions.Administration.UsersManage, Roles.Admin)]
    [InlineData(Permissions.Administration.SettingsSecurity, Roles.Admin)]
    [InlineData(Permissions.Administration.AuditViewAll, Roles.Admin)]
    // Separation of duties: only the Manager overrides discounts, cancels sales, pays suppliers, voids payments.
    [InlineData(Permissions.Sales.DiscountOverride, Roles.Manager)]
    [InlineData(Permissions.Sales.Cancel, Roles.Manager)]
    [InlineData(Permissions.Sales.ReturnsApprove, Roles.Manager)]
    [InlineData(Permissions.Finance.SupplierPaymentsCreate, Roles.Manager)]
    [InlineData(Permissions.Finance.PaymentsVoid, Roles.Manager)]
    [InlineData(Permissions.Finance.ExpensesManage, Roles.Manager)]
    // Counter work: Manager and Sales Employee only (Admin does not operate the POS).
    [InlineData(Permissions.Sales.Pos, Roles.Manager, Roles.SalesEmployee)]
    [InlineData(Permissions.Sales.RegisterOperate, Roles.Manager, Roles.SalesEmployee)]
    // Opening stock is a setup task for Admin and Manager (docs/BUSINESS_WORKFLOWS.md).
    [InlineData(Permissions.Inventory.OpeningBalance, Roles.Admin, Roles.Manager)]
    // Receiving: Manager and Inventory Officer.
    [InlineData(Permissions.Purchasing.Receive, Roles.Manager, Roles.InventoryOfficer)]
    // Approvals: Admin and Manager.
    [InlineData(Permissions.Purchasing.PurchaseOrdersApprove, Roles.Admin, Roles.Manager)]
    [InlineData(Permissions.Inventory.AdjustApprove, Roles.Admin, Roles.Manager)]
    // Costs and profit are never visible to sales staff or suppliers.
    [InlineData(Permissions.Reports.Profit, Roles.Admin, Roles.Manager)]
    [InlineData(Permissions.Inventory.ValuationView, Roles.Admin, Roles.Manager, Roles.InventoryOfficer)]
    // Stock availability for the POS: every staff role, never suppliers.
    [InlineData(Permissions.Inventory.AvailabilityView, Roles.Admin, Roles.Manager, Roles.SalesEmployee, Roles.InventoryOfficer)]
    public void Sensitive_permissions_belong_only_to_the_expected_roles(string permission, params string[] expectedRoles)
    {
        var holders = Roles.All.Where(r => RolePermissionMap.For(r).Contains(permission));

        Assert.Equal(expectedRoles.Order(StringComparer.Ordinal), holders.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Supplier_role_is_confined_to_the_supplier_portal()
    {
        var permissions = RolePermissionMap.For(Roles.Supplier);

        Assert.All(permissions, p => Assert.True(
            p.StartsWith("supplierportal.", StringComparison.Ordinal) || p == Permissions.Dashboards.Supplier, p));
    }

    [Fact]
    public void Supplier_portal_permissions_belong_only_to_suppliers()
    {
        var portal = Permissions.All.Where(p => p.StartsWith("supplierportal.", StringComparison.Ordinal)).ToList();

        Assert.All(Roles.Staff, role => Assert.Empty(RolePermissionMap.For(role).Intersect(portal)));
    }

    [Fact]
    public void Combined_roles_get_the_union_of_permissions()
    {
        var combined = RolePermissionMap.For([Roles.Admin, Roles.Manager]);

        Assert.Contains(Permissions.Administration.UsersManage, combined);
        Assert.Contains(Permissions.Sales.Pos, combined);
    }

    [Fact]
    public void Unknown_roles_have_no_permissions()
    {
        Assert.Empty(RolePermissionMap.For("Intruder"));
    }
}
