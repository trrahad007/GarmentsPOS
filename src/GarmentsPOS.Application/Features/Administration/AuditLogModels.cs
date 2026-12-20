using GarmentsPOS.Domain.Administration;

namespace GarmentsPOS.Application.Features.Administration;

/// <summary>Audit log filter. Dates are Dhaka business days (inclusive); <see cref="User"/> matches part of the user name.</summary>
public sealed record AuditLogQuery(
    string? Entity = null,
    string? EntityId = null,
    AuditAction? Action = null,
    string? User = null,
    DateOnly? From = null,
    DateOnly? To = null,
    int? Page = null,
    int? PageSize = null);

public sealed record AuditLogRow(long Id, DateTime AtLocal, string? UserName, AuditAction Action, string EntityName, string EntityId, IReadOnlyList<string> ChangedFields);

/// <summary>One changed value. Null means no value (a create has no old values; a delete no new ones).</summary>
public sealed record AuditChange(string Field, string? OldValue, string? NewValue);

public sealed record AuditLogDetails(
    long Id,
    DateTime AtLocal,
    string? UserName,
    AuditAction Action,
    string EntityName,
    string EntityId,
    string? IpAddress,
    string? CorrelationId,
    IReadOnlyList<AuditChange> Changes);
