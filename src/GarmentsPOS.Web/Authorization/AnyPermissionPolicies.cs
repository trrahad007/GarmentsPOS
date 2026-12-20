using System.Security.Claims;
using GarmentsPOS.Application.Security;

namespace GarmentsPOS.Web.Authorization;

/// <summary>
/// Policies satisfied by any one of several permissions, for pages whose content the service narrows further
/// (e.g. invoice history: <c>sales.view.all</c> sees every sale, <c>sales.view.own</c> only the user's own).
/// The navigation menu uses the same names, so a link shows exactly when its page admits the user.
/// </summary>
public static class AnyPermissionPolicies
{
    public const string SalesHistory = "any:sales.view";

    /// <summary>Taking or approving returns.</summary>
    public const string SalesReturns = "any:sales.returns";

    /// <summary>Managing (scrap) or restocking rejected goods.</summary>
    public const string Rejections = "any:inventory.rejections";

    /// <summary>All sales figures, or a salesperson's own.</summary>
    public const string SalesReports = "any:reports.sales";

    /// <summary>Requesting or approving stock adjustments.</summary>
    public const string StockAdjustments = "any:inventory.adjust";

    /// <summary>Recording expenses, or reading the shop's money figures.</summary>
    public const string Expenses = "any:finance.expenses";

    /// <summary>The whole audit log, or business records only.</summary>
    public const string Audit = "any:audit.view";

    public static IReadOnlyDictionary<string, string[]> All { get; } = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [SalesHistory] = [Permissions.Sales.ViewOwn, Permissions.Sales.ViewAll],
        [SalesReturns] = [Permissions.Sales.ReturnsCreate, Permissions.Sales.ReturnsApprove],
        [Rejections] = [Permissions.Inventory.RejectionsManage, Permissions.Inventory.RejectionsRestock],
        [SalesReports] = [Permissions.Reports.Sales, Permissions.Reports.SalesOwn],
        [StockAdjustments] = [Permissions.Inventory.AdjustRequest, Permissions.Inventory.AdjustApprove],
        [Expenses] = [Permissions.Finance.ExpensesManage, Permissions.Finance.BalancesView],
        [Audit] = [Permissions.Administration.AuditViewBusiness, Permissions.Administration.AuditViewAll],
    };

    /// <summary>Whether <paramref name="user"/> passes <paramref name="policyOrPermission"/> (a permission or one of these policies).</summary>
    public static bool Allows(ClaimsPrincipal user, string policyOrPermission)
    {
        ArgumentNullException.ThrowIfNull(user);
        return All.TryGetValue(policyOrPermission, out var anyOf)
            ? anyOf.Any(p => user.HasClaim(AppClaimTypes.Permission, p))
            : user.HasClaim(AppClaimTypes.Permission, policyOrPermission);
    }
}
