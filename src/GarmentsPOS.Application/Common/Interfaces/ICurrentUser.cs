namespace GarmentsPOS.Application.Common.Interfaces;

/// <summary>
/// The user performing the current operation, read from the sign-in claims.
/// Outside a request (seeding, background work) the user is anonymous and holds no permissions.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    string? UserId { get; }

    string? UserName { get; }

    /// <summary>Set for staff logins linked to an employee.</summary>
    int? EmployeeId { get; }

    /// <summary>Set for supplier-portal logins. Supplier queries must filter by this value.</summary>
    int? SupplierId { get; }

    bool HasPermission(string permission);
}
