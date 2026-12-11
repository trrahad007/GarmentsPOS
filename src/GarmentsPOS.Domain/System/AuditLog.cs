namespace GarmentsPOS.Domain.Administration;

/// <summary>Append-only record of a change to an audited entity. Written by the persistence layer.</summary>
public sealed class AuditLog
{
    public long Id { get; set; }

    public string? UserId { get; set; }

    public string? UserName { get; set; }

    public AuditAction Action { get; set; }

    public required string EntityName { get; set; }

    public required string EntityId { get; set; }

    /// <summary>JSON object of the changed properties' previous values (null for creates).</summary>
    public string? OldValues { get; set; }

    /// <summary>JSON object of the changed properties' new values (null for hard deletes).</summary>
    public string? NewValues { get; set; }

    public string? IpAddress { get; set; }

    public string? CorrelationId { get; set; }

    public DateTime CreatedAt { get; set; }
}
