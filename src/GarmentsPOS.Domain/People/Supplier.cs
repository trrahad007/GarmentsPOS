using GarmentsPOS.Domain.Common;

namespace GarmentsPOS.Domain.People;

/// <summary>A supplier company. Supplier portal logins are linked to exactly one supplier.</summary>
public sealed class Supplier : AuditableEntity, ISoftDeletable
{
    public required string SupplierCode { get; set; }

    public required string SupplierName { get; set; }

    public string? CompanyName { get; set; }

    public string? ContactPerson { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? Address { get; set; }

    /// <summary>Agreed payment terms in days after goods receipt (0 = on delivery).</summary>
    public int PaymentTermsDays { get; set; }

    public bool IsActive { get; set; } = true;

    public bool IsDeleted { get; set; }

    public DateTime? DeletedAt { get; set; }

    public string? DeletedById { get; set; }
}
