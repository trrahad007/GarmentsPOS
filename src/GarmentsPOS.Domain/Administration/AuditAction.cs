namespace GarmentsPOS.Domain.Administration;

/// <summary>What happened to an audited record.</summary>
public enum AuditAction
{
    Create,
    Update,
    SoftDelete,
    Delete,
}
