using GarmentsPOS.Domain.Common;

namespace GarmentsPOS.Domain.People;

/// <summary>A member of staff. A staff login (<c>ApplicationUser</c>) may be linked to at most one employee.</summary>
public sealed class Employee : AuditableEntity, ISoftDeletable
{
    public required string EmployeeCode { get; set; }

    public required string FullName { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? Address { get; set; }

    public required string Designation { get; set; }

    public DateOnly JoiningDate { get; set; }

    public EmploymentStatus EmploymentStatus { get; set; } = EmploymentStatus.Active;

    public string? NationalId { get; set; }

    public bool IsDeleted { get; set; }

    public DateTime? DeletedAt { get; set; }

    public string? DeletedById { get; set; }
}
