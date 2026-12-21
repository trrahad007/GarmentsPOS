using System.Security.Claims;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Authorization;

namespace GarmentsPOS.Web.Navigation;

/// <summary>One sidebar link. Shown only to users holding <see cref="Permission"/> (a permission, or a policy from <see cref="AnyPermissionPolicies"/>).</summary>
public sealed record NavItem(string Title, string Icon, string Area, string Controller, string Action, string Permission, string Section)
{
    /// <summary>Used instead of <see cref="Title"/> when a user sees several links with the same title (e.g. two dashboards).</summary>
    public string? DistinctTitle { get; init; }
}

/// <summary>
/// The application menu. Each module adds its pages here when they exist, so the sidebar never links to a page
/// that is missing. Visibility follows permissions, but every page is still protected by its own policy.
/// </summary>
public static class NavigationMenu
{
    public const string Overview = "Overview";
    public const string CatalogSection = "Catalog";
    public const string InventorySection = "Inventory";
    public const string PeopleSection = "People";
    public const string PurchasingSection = "Purchasing";
    public const string SalesSection = "Sales";
    public const string FinanceSection = "Finance";
    public const string ReportsSection = "Reports";
    public const string SupplierSection = "Your orders";
    public const string SystemSection = "System";

    public static IReadOnlyList<NavItem> Items { get; } =
    [
        new("Dashboard", "layout-dashboard", "Admin", "Dashboard", "Index", Permissions.Dashboards.Admin, Overview) { DistinctTitle = "Admin dashboard" },
        new("Dashboard", "layout-dashboard", "Manager", "Dashboard", "Index", Permissions.Dashboards.Manager, Overview) { DistinctTitle = "Manager dashboard" },
        new("Dashboard", "layout-dashboard", "Inventory", "Dashboard", "Index", Permissions.Dashboards.Inventory, Overview) { DistinctTitle = "Inventory dashboard" },
        new("Dashboard", "layout-dashboard", "Sales", "Dashboard", "Index", Permissions.Dashboards.Sales, Overview) { DistinctTitle = "Sales dashboard" },
        new("Dashboard", "layout-dashboard", "Supplier", "Dashboard", "Index", Permissions.Dashboards.Supplier, Overview) { DistinctTitle = "Supplier dashboard" },
        new("Point of sale", "shopping-cart", "Sales", "Pos", "Index", Permissions.Sales.Pos, SalesSection),
        new("Cash register", "wallet", "Sales", "Register", "Index", Permissions.Sales.RegisterOperate, SalesSection),
        new("Invoices", "file-text", "Sales", "Invoices", "Index", AnyPermissionPolicies.SalesHistory, SalesSection),
        new("Returns", "inbox", "Sales", "Returns", "Index", AnyPermissionPolicies.SalesReturns, SalesSection),
        new("Exchange", "history", "Sales", "Exchanges", "Index", Permissions.Sales.ReturnsCreate, SalesSection),
        new("Register sessions", "receipt", "Sales", "RegisterSessions", "Index", Permissions.Sales.RegisterViewAll, SalesSection),
        new("Products", "package", "Catalog", "Products", "Index", Permissions.Catalog.View, CatalogSection),
        new("Catalog setup", "settings", "Catalog", "Setup", "Index", Permissions.Catalog.Manage, CatalogSection),
        new("Stock", "clipboard-list", "Inventory", "Stock", "Index", Permissions.Inventory.View, InventorySection),
        new("Low stock", "triangle-alert", "Inventory", "Stock", "Low", Permissions.Inventory.View, InventorySection),
        new("Stock movements", "history", "Inventory", "Stock", "Movements", Permissions.Inventory.View, InventorySection),
        new("Rejections", "package-x", "Inventory", "Rejections", "Index", AnyPermissionPolicies.Rejections, InventorySection),
        new("Adjustments", "clipboard-list", "Inventory", "Adjustments", "Index", AnyPermissionPolicies.StockAdjustments, InventorySection),
        new("Transfers", "truck", "Inventory", "Transfers", "Index", Permissions.Inventory.Transfer, InventorySection),
        new("Opening stock", "boxes", "Inventory", "OpeningStock", "Index", Permissions.Inventory.OpeningBalance, InventorySection),
        new("Purchase orders", "file-text", "Purchasing", "Orders", "Index", Permissions.Purchasing.PurchaseOrdersView, PurchasingSection),
        new("Goods receipts", "truck", "Purchasing", "Receipts", "Index", Permissions.Purchasing.PurchaseOrdersView, PurchasingSection),
        new("Purchase returns", "package", "Purchasing", "Returns", "Index", Permissions.Purchasing.PurchaseOrdersView, PurchasingSection),
        new("Purchase orders", "file-text", "Supplier", "Orders", "Index", Permissions.SupplierPortal.OrdersView, SupplierSection),
        new("Account", "wallet", "Supplier", "Account", "Index", Permissions.SupplierPortal.FinanceView, SupplierSection),
        new("Customers", "users", "People", "Customers", "Index", Permissions.Parties.CustomersView, PeopleSection),
        new("Suppliers", "truck", "People", "Suppliers", "Index", Permissions.Parties.SuppliersView, PeopleSection),
        new("Employees", "user-cog", "People", "Employees", "Index", Permissions.Administration.EmployeesView, PeopleSection),
        new("Expenses", "receipt", "Finance", "Expenses", "Index", AnyPermissionPolicies.Expenses, FinanceSection),
        new("Expense categories", "settings", "Finance", "Expenses", "Categories", Permissions.Finance.ExpensesManage, FinanceSection),
        new("Sales report", "receipt", "Reports", "Sales", "Index", AnyPermissionPolicies.SalesReports, ReportsSection),
        new("Profit and loss", "file-text", "Reports", "ProfitAndLoss", "Index", Permissions.Reports.Profit, ReportsSection),
        new("Purchasing report", "truck", "Reports", "Purchasing", "Index", Permissions.Reports.Purchasing, ReportsSection),
        new("Inventory report", "package", "Reports", "Inventory", "Index", Permissions.Reports.Inventory, ReportsSection),
        new("Employee sales", "users", "Reports", "Employees", "Index", Permissions.Reports.Employees, ReportsSection),
        new("Users", "key-round", "Admin", "Users", "Index", Permissions.Administration.UsersView, SystemSection),
        new("Audit log", "shield-check", "Administration", "Audit", "Index", AnyPermissionPolicies.Audit, SystemSection),
        new("Settings", "settings", "Administration", "Settings", "Index", Permissions.Administration.SettingsBusiness, SystemSection),
        new("Payments and registers", "wallet", "Administration", "TillSetup", "Index", Permissions.Administration.SettingsBusiness, SystemSection),
        new("Health check", "circle-check", "Administration", "Health", "Index", Permissions.Administration.SystemHealth, SystemSection),
    ];

    /// <summary>The links a user may see, grouped by section in menu order, with clashing titles made distinct.</summary>
    public static IReadOnlyList<IGrouping<string, (NavItem Item, string Title)>> For(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var visible = Items.Where(i => AnyPermissionPolicies.Allows(user, i.Permission)).ToList();
        var duplicateTitles = visible.GroupBy(i => i.Title, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);

        return visible
            .Select(i => (Item: i, Title: duplicateTitles.Contains(i.Title) ? i.DistinctTitle ?? i.Title : i.Title))
            .GroupBy(x => x.Item.Section, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Where a user lands after signing in: the first dashboard they may open, or null.</summary>
    public static NavItem? HomeFor(ClaimsPrincipal user) =>
        Items.FirstOrDefault(i => i.Section == Overview && AnyPermissionPolicies.Allows(user, i.Permission));
}

/// <summary>A breadcrumb step. The last step has no URL.</summary>
public sealed record Breadcrumb(string Title, string? Url = null);

/// <summary>Content for the shared empty-state partial.</summary>
public sealed record EmptyState(string Icon, string Title, string Text);
