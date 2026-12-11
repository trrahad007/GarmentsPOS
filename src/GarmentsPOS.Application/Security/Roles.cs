namespace GarmentsPOS.Application.Security;

/// <summary>The five application roles (docs/ROLE_PERMISSIONS.md). Names are stored in AspNetRoles.</summary>
public static class Roles
{
    public const string Admin = "Admin";
    public const string Manager = "Manager";
    public const string SalesEmployee = "SalesEmployee";
    public const string InventoryOfficer = "InventoryOfficer";
    public const string Supplier = "Supplier";

    /// <summary>Every role, in display order.</summary>
    public static IReadOnlyList<string> All { get; } = [Admin, Manager, SalesEmployee, InventoryOfficer, Supplier];

    /// <summary>Roles held by staff logins (linked to an employee); <see cref="Supplier"/> is the only external role.</summary>
    public static IReadOnlyList<string> Staff { get; } = [Admin, Manager, SalesEmployee, InventoryOfficer];

    public static string DisplayName(string role) => role switch
    {
        SalesEmployee => "Sales Employee",
        InventoryOfficer => "Inventory Officer",
        _ => role,
    };
}
