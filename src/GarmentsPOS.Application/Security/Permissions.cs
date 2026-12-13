using System.Reflection;

namespace GarmentsPOS.Application.Security;

/// <summary>
/// Every permission in GarmentsPOS. Each is also an authorization policy of the same name:
/// <c>[Authorize(Policy = Permissions.Sales.Cancel)]</c>. Which roles hold which permission is defined
/// once, in <see cref="RolePermissionMap"/> (docs/ROLE_PERMISSIONS.md §3).
/// </summary>
public static class Permissions
{
    public static class Dashboards
    {
        public const string Admin = "dashboard.admin";
        public const string Manager = "dashboard.manager";
        public const string Sales = "dashboard.sales";
        public const string Inventory = "dashboard.inventory";
        public const string Supplier = "dashboard.supplier";
    }

    public static class Administration
    {
        public const string UsersView = "users.view";
        public const string UsersManage = "users.manage";
        public const string EmployeesView = "employees.view";
        public const string EmployeesManage = "employees.manage";
        public const string SettingsBusiness = "settings.business";
        public const string SettingsSecurity = "settings.security";
        public const string AuditViewBusiness = "audit.view.business";
        public const string AuditViewAll = "audit.view.all";
        public const string SystemHealth = "system.health";
    }

    public static class Catalog
    {
        public const string View = "catalog.view";
        public const string Manage = "catalog.manage";
        public const string VariantsManage = "catalog.variants.manage";
        public const string PricesEdit = "catalog.prices.edit";
    }

    public static class Parties
    {
        public const string SuppliersView = "suppliers.view";
        public const string SuppliersManage = "suppliers.manage";
        public const string CustomersView = "customers.view";
        public const string CustomersManage = "customers.manage";
        public const string CustomersCreditLimitEdit = "customers.creditlimit.edit";
    }

    public static class Purchasing
    {
        public const string PurchaseOrdersView = "purchasing.po.view";
        public const string PurchaseOrdersCreate = "purchasing.po.create";
        public const string PurchaseOrdersApprove = "purchasing.po.approve";
        public const string PurchaseOrdersCancel = "purchasing.po.cancel";
        public const string Receive = "purchasing.receive";
        public const string ReturnsCreate = "purchasing.returns.create";
        public const string ReturnsApprove = "purchasing.returns.approve";
    }

    /// <summary>Supplier portal. Every action is additionally limited to the signed-in supplier's own records.</summary>
    public static class SupplierPortal
    {
        public const string OrdersView = "supplierportal.orders.view";
        public const string OrdersRespond = "supplierportal.orders.respond";
        public const string ShipmentsManage = "supplierportal.shipments.manage";
        public const string FinanceView = "supplierportal.finance.view";
    }

    public static class Inventory
    {
        public const string View = "inventory.view";
        public const string AvailabilityView = "inventory.availability.view";
        public const string AdjustRequest = "inventory.adjust.request";
        public const string AdjustApprove = "inventory.adjust.approve";
        public const string Transfer = "inventory.transfer";
        public const string RejectionsManage = "inventory.rejections.manage";
        public const string RejectionsRestock = "inventory.rejections.restock";
        public const string ValuationView = "inventory.valuation.view";
        public const string OpeningBalance = "inventory.opening";
    }

    public static class Sales
    {
        public const string RegisterOperate = "register.operate";
        public const string RegisterViewAll = "register.view.all";
        public const string Pos = "sales.pos";
        public const string ViewOwn = "sales.view.own";
        public const string ViewAll = "sales.view.all";
        public const string DiscountOverride = "sales.discount.override";
        public const string Cancel = "sales.cancel";
        public const string ReturnsCreate = "sales.returns.create";
        public const string ReturnsApprove = "sales.returns.approve";
        public const string DuesCollect = "customers.dues.collect";
    }

    public static class Finance
    {
        public const string PaymentsView = "finance.payments.view";
        public const string SupplierPaymentsCreate = "finance.supplierpayments.create";
        public const string PaymentsVoid = "finance.payments.void";
        public const string ExpensesManage = "finance.expenses.manage";
        public const string BalancesView = "finance.balances.view";
    }

    public static class Reports
    {
        public const string Sales = "reports.sales";
        public const string SalesOwn = "reports.sales.own";
        public const string Profit = "reports.profit";
        public const string Purchasing = "reports.purchasing";
        public const string Inventory = "reports.inventory";
        public const string Employees = "reports.employees";
        public const string Export = "reports.export";
    }

    public static class Assistant
    {
        public const string Use = "assistant.use";
    }

    /// <summary>All permission codes, discovered from the constants above.</summary>
    public static IReadOnlyList<string> All { get; } = typeof(Permissions)
        .GetNestedTypes(BindingFlags.Public | BindingFlags.Static)
        .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
        .Where(f => f is { IsLiteral: true, IsInitOnly: false } && f.FieldType == typeof(string))
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToArray();

    private static readonly HashSet<string> AllSet = new(All, StringComparer.Ordinal);

    public static bool IsKnown(string? permission) => permission is not null && AllSet.Contains(permission);
}
