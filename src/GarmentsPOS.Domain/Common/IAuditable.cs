namespace GarmentsPOS.Domain.Common;

/// <summary>
/// Entities whose creation and last change are stamped automatically (UTC) and written to the audit log.
/// The values are set by the persistence layer; application code must not assign them.
/// </summary>
public interface IAuditable
{
    DateTime CreatedAt { get; set; }

    string? CreatedById { get; set; }

    DateTime? UpdatedAt { get; set; }

    string? UpdatedById { get; set; }
}
