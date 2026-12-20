using GarmentsPOS.Application.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Authorization;

namespace GarmentsPOS.Web.Authorization;

/// <summary>
/// Second layer of defence: controllers in a role area only admit the roles that work in that area,
/// on top of each action's permission policy (docs/ROLE_PERMISSIONS.md §1).
/// </summary>
internal sealed class AreaAuthorizationConvention : IControllerModelConvention
{
    public static IReadOnlyDictionary<string, string[]> AreaRoles { get; } = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["Admin"] = [Roles.Admin],
        ["Manager"] = [Roles.Manager, Roles.Admin],
        ["Sales"] = [Roles.SalesEmployee, Roles.Manager, Roles.Admin], // Admin: register sessions only (register.view.all); no selling permissions
        ["Inventory"] = [Roles.InventoryOfficer, Roles.Manager, Roles.Admin],
        ["Supplier"] = [Roles.Supplier],
        ["Catalog"] = [Roles.Admin, Roles.Manager, Roles.InventoryOfficer, Roles.SalesEmployee],
        ["People"] = [Roles.Admin, Roles.Manager, Roles.InventoryOfficer, Roles.SalesEmployee], // sales staff: customers only
        ["Purchasing"] = [Roles.Admin, Roles.Manager, Roles.InventoryOfficer],
        ["Finance"] = [Roles.Admin, Roles.Manager],
        ["Administration"] = [Roles.Admin, Roles.Manager], // audit log: managers see business records only (checked in the service)
        ["Reports"] = [Roles.Admin, Roles.Manager, Roles.SalesEmployee, Roles.InventoryOfficer], // each report checks its own reports.* permission
    };

    public void Apply(ControllerModel controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        if (!controller.RouteValues.TryGetValue("area", out var area) || area is null)
        {
            return;
        }

        if (!AreaRoles.TryGetValue(area, out var roles))
        {
            throw new InvalidOperationException(
                $"Area '{area}' on {controller.ControllerType.Name} has no role guard. Add it to {nameof(AreaAuthorizationConvention)}.{nameof(AreaRoles)}.");
        }

        var policy = new AuthorizationPolicyBuilder().RequireRole(roles).Build();
        controller.Filters.Add(new AuthorizeFilter(policy));
    }
}
