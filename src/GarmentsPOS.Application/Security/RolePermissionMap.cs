using static GarmentsPOS.Application.Security.Permissions;

namespace GarmentsPOS.Application.Security;

/// <summary>
/// The single source of truth for which role holds which permission (docs/ROLE_PERMISSIONS.md §3).
/// Admin administers the system and can see everything, but does not operate the POS or approve
/// stock/money movements (separation of duties). Give the shop owner both Admin and Manager if needed.
/// </summary>
public static class RolePermissionMap
{
    private static readonly Dictionary<string, HashSet<string>> Map = new(StringComparer.Ordinal)
    {
        [Roles.Admin] =
        [
            Dashboards.Admin,
            Administration.UsersView, Administration.UsersManage,
            Administration.EmployeesView, Administration.EmployeesManage,
            Administration.SettingsBusiness, Administration.SettingsSecurity,
            Administration.AuditViewBusiness, Administration.AuditViewAll,
            Administration.SystemHealth,
            Catalog.View, Catalog.Manage, Catalog.VariantsManage, Catalog.PricesEdit,
            Parties.SuppliersView, Parties.SuppliersManage,
            Parties.CustomersView, Parties.CustomersManage, Parties.CustomersCreditLimitEdit,
            Purchasing.PurchaseOrdersView, Purchasing.PurchaseOrdersCreate,
            Purchasing.PurchaseOrdersApprove, Purchasing.PurchaseOrdersCancel,
            Purchasing.ReturnsApprove,
            Permissions.Inventory.View, Permissions.Inventory.AvailabilityView,
            Permissions.Inventory.AdjustApprove, Permissions.Inventory.RejectionsRestock,
            Permissions.Inventory.ValuationView, Permissions.Inventory.OpeningBalance,
            Permissions.Sales.RegisterViewAll, Permissions.Sales.ViewAll,
            Finance.PaymentsView, Finance.BalancesView,
            Reports.Sales, Reports.Profit, Reports.Purchasing, Reports.Inventory,
            Reports.Employees, Reports.Export,
            Assistant.Use,
        ],

        [Roles.Manager] =
        [
            Dashboards.Manager,
            Administration.EmployeesView,
            Administration.SettingsBusiness,
            Administration.AuditViewBusiness,
            Catalog.View, Catalog.Manage, Catalog.VariantsManage, Catalog.PricesEdit,
            Parties.SuppliersView, Parties.SuppliersManage,
            Parties.CustomersView, Parties.CustomersManage, Parties.CustomersCreditLimitEdit,
            Purchasing.PurchaseOrdersView, Purchasing.PurchaseOrdersCreate,
            Purchasing.PurchaseOrdersApprove, Purchasing.PurchaseOrdersCancel,
            Purchasing.Receive, Purchasing.ReturnsCreate, Purchasing.ReturnsApprove,
            Permissions.Inventory.View, Permissions.Inventory.AvailabilityView,
            Permissions.Inventory.AdjustRequest, Permissions.Inventory.AdjustApprove,
            Permissions.Inventory.Transfer, Permissions.Inventory.RejectionsManage,
            Permissions.Inventory.RejectionsRestock, Permissions.Inventory.ValuationView,
            Permissions.Inventory.OpeningBalance,
            Permissions.Sales.RegisterOperate, Permissions.Sales.RegisterViewAll,
            Permissions.Sales.Pos, Permissions.Sales.ViewOwn, Permissions.Sales.ViewAll,
            Permissions.Sales.DiscountOverride, Permissions.Sales.Cancel,
            Permissions.Sales.ReturnsCreate, Permissions.Sales.ReturnsApprove,
            Permissions.Sales.DuesCollect,
            Finance.PaymentsView, Finance.SupplierPaymentsCreate, Finance.PaymentsVoid,
            Finance.ExpensesManage, Finance.BalancesView,
            Reports.Sales, Reports.Profit, Reports.Purchasing, Reports.Inventory,
            Reports.Employees, Reports.Export,
            Assistant.Use,
        ],

        [Roles.SalesEmployee] =
        [
            Dashboards.Sales,
            Catalog.View,
            Parties.CustomersView, Parties.CustomersManage,
            Permissions.Inventory.AvailabilityView,
            Permissions.Sales.RegisterOperate, Permissions.Sales.Pos, Permissions.Sales.ViewOwn,
            Permissions.Sales.ReturnsCreate, Permissions.Sales.DuesCollect,
            Reports.SalesOwn,
        ],

        [Roles.InventoryOfficer] =
        [
            Dashboards.Inventory,
            Catalog.View, Catalog.VariantsManage,
            Parties.SuppliersView,
            Purchasing.PurchaseOrdersView, Purchasing.PurchaseOrdersCreate,
            Purchasing.Receive, Purchasing.ReturnsCreate,
            Permissions.Inventory.View, Permissions.Inventory.AvailabilityView,
            Permissions.Inventory.AdjustRequest, Permissions.Inventory.Transfer,
            Permissions.Inventory.RejectionsManage, Permissions.Inventory.ValuationView,
            Reports.Purchasing, Reports.Inventory, Reports.Export,
        ],

        [Roles.Supplier] =
        [
            Dashboards.Supplier,
            SupplierPortal.OrdersView, SupplierPortal.OrdersRespond,
            SupplierPortal.ShipmentsManage, SupplierPortal.FinanceView,
        ],
    };

    /// <summary>Permissions held by one role (empty for an unknown role).</summary>
    public static IReadOnlySet<string> For(string role) =>
        Map.TryGetValue(role, out var permissions) ? permissions : new HashSet<string>();

    /// <summary>Union of the permissions of several roles.</summary>
    public static IReadOnlySet<string> For(IEnumerable<string> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var role in roles)
        {
            result.UnionWith(For(role));
        }

        return result;
    }
}
