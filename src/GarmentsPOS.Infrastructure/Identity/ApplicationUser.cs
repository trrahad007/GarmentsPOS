using GarmentsPOS.Domain.Common;
using GarmentsPOS.Domain.People;
using Microsoft.AspNetCore.Identity;

namespace GarmentsPOS.Infrastructure.Identity;

/// <summary>
/// A login. Staff logins link to an <see cref="Employee"/>, supplier-portal logins to a <see cref="Supplier"/>;
/// never both (enforced by a check constraint). Deactivated users cannot sign in and lose existing sessions.
/// </summary>
public sealed class ApplicationUser : IdentityUser, IAuditable
{
    public required string FullName { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Forces a password change at next sign-in (seeded and admin-created accounts).</summary>
    public bool MustChangePassword { get; set; }

    public DateTime? LastLoginAt { get; set; }

    public int? EmployeeId { get; set; }

    public Employee? Employee { get; set; }

    public int? SupplierId { get; set; }

    public Supplier? Supplier { get; set; }

    public DateTime CreatedAt { get; set; }

    public string? CreatedById { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public string? UpdatedById { get; set; }
}
