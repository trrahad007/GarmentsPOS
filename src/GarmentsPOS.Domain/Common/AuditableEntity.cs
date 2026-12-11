namespace GarmentsPOS.Domain.Common;

/// <summary>Base type for business entities: integer key plus automatic audit stamps.</summary>
public abstract class AuditableEntity : Entity, IAuditable
{
    public DateTime CreatedAt { get; set; }

    public string? CreatedById { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public string? UpdatedById { get; set; }
}
