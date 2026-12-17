using System.Reflection;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Web.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Authorization;

namespace GarmentsPOS.IntegrationTests.Security;

/// <summary>
/// Enforces CLAUDE.md: every controller action states its authorization explicitly, policies name real
/// permissions, and role names are never hard-coded on actions (permissions are used instead).
/// </summary>
public sealed class ControllerAuthorizationConventionTests
{
    private static readonly Assembly WebAssembly = typeof(AreaAuthorizationConvention).Assembly;

    public static TheoryData<string> Actions => new(ActionMethods().Select(Describe));

    [Fact]
    public void The_web_project_has_controller_actions_to_check()
    {
        Assert.NotEmpty(ActionMethods());
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public void Every_action_declares_its_authorization(string action)
    {
        var method = ActionMethods().Single(m => Describe(m) == action);
        var attributes = AuthAttributes(method).ToList();

        Assert.True(attributes.Count > 0, $"{action} needs [AllowAnonymous] or [Authorize(Policy = Permissions.…)] on the action or controller.");
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public void Policies_are_known_permissions_and_roles_are_not_hard_coded(string action)
    {
        var method = ActionMethods().Single(m => Describe(m) == action);

        foreach (var authorize in AuthAttributes(method).OfType<AuthorizeAttribute>())
        {
            Assert.True(authorize.Policy is null || Permissions.IsKnown(authorize.Policy) || IsKnownAnyOf(authorize.Policy), $"{action}: unknown policy '{authorize.Policy}'.");
            Assert.True(authorize.Roles is null, $"{action}: use a permission policy instead of Roles = \"{authorize.Roles}\".");
        }
    }

    /// <summary>An any-of policy counts as known when every permission it accepts is known.</summary>
    private static bool IsKnownAnyOf(string policy) =>
        AnyPermissionPolicies.All.TryGetValue(policy, out var anyOf) && anyOf.All(Permissions.IsKnown);

    [Fact]
    public void Any_of_policies_admit_each_of_their_permissions_and_nothing_else()
    {
        static System.Security.Claims.ClaimsPrincipal With(params string[] permissions) => new(new System.Security.Claims.ClaimsIdentity(
            permissions.Select(p => new System.Security.Claims.Claim(AppClaimTypes.Permission, p)), "Test"));

        Assert.True(AnyPermissionPolicies.Allows(With(Permissions.Sales.ViewOwn), AnyPermissionPolicies.SalesHistory));
        Assert.True(AnyPermissionPolicies.Allows(With(Permissions.Sales.ViewAll), AnyPermissionPolicies.SalesHistory));
        Assert.False(AnyPermissionPolicies.Allows(With(Permissions.Sales.Pos), AnyPermissionPolicies.SalesHistory));
        Assert.False(AnyPermissionPolicies.Allows(With(), AnyPermissionPolicies.SalesHistory));
    }

    [Fact]
    public void Area_guard_rejects_an_area_without_configured_roles()
    {
        var controller = new ControllerModel(typeof(Controller).GetTypeInfo(), []) { RouteValues = { ["area"] = "Unknown" } };

        Assert.Throws<InvalidOperationException>(() => new AreaAuthorizationConvention().Apply(controller));
    }

    [Fact]
    public void Area_guard_adds_a_role_filter_for_known_areas()
    {
        var controller = new ControllerModel(typeof(Controller).GetTypeInfo(), []) { RouteValues = { ["area"] = "Supplier" } };

        new AreaAuthorizationConvention().Apply(controller);

        var filter = Assert.IsType<AuthorizeFilter>(Assert.Single(controller.Filters));
        var requirement = Assert.Single(filter.Policy!.Requirements.OfType<Microsoft.AspNetCore.Authorization.Infrastructure.RolesAuthorizationRequirement>());
        Assert.Equal([Roles.Supplier], requirement.AllowedRoles);
    }

    private static IEnumerable<Attribute> AuthAttributes(MethodInfo method) =>
        method.GetCustomAttributes(inherit: true).Concat(method.DeclaringType!.GetCustomAttributes(inherit: true))
            .OfType<Attribute>()
            .Where(a => a is IAllowAnonymous or IAuthorizeData);

    private static List<MethodInfo> ActionMethods() =>
        WebAssembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsPublic: true } && typeof(ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => !m.IsSpecialName && m.GetCustomAttribute<NonActionAttribute>() is null)
            .ToList();

    private static string Describe(MethodInfo method) =>
        $"{method.DeclaringType!.FullName!.Replace("GarmentsPOS.Web.", string.Empty, StringComparison.Ordinal)}.{method.Name}({string.Join(",", method.GetParameters().Select(p => p.ParameterType.Name))})";
}
