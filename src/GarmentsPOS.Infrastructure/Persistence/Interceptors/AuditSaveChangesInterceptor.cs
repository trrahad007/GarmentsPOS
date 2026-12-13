using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Domain.Common;
using GarmentsPOS.Domain.Administration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace GarmentsPOS.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Applies the persistence rules from docs/DATABASE_DESIGN.md §2 on every save:
/// <list type="bullet">
/// <item>stamps <see cref="IAuditable"/> created/updated fields from <see cref="IClock"/> and <see cref="ICurrentUser"/>;</item>
/// <item>turns deletes of <see cref="ISoftDeletable"/> entities into soft deletes;</item>
/// <item>refuses to delete <see cref="IFinancialRecord"/> entities;</item>
/// <item>writes an <see cref="AuditLog"/> row per audited change, in the same database transaction as the change.</item>
/// </list>
/// </summary>
public sealed class AuditSaveChangesInterceptor(IClock clock, ICurrentUser currentUser, IRequestContext requestContext)
    : SaveChangesInterceptor
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Never written to the audit log, and changes to them alone do not count as an update.</summary>
    private static readonly HashSet<string> NonAuditedProperties =
    [
        nameof(IAuditable.CreatedAt),
        nameof(IAuditable.CreatedById),
        nameof(IAuditable.UpdatedAt),
        nameof(IAuditable.UpdatedById),
        "RowVersion",
        nameof(IConcurrencyVersioned.Version),

        // Identity bookkeeping that changes on every sign-in or password operation.
        "SecurityStamp",
        "ConcurrencyStamp",
        "AccessFailedCount",
        "LastLoginAt",
    ];

    /// <summary>Audited (so the change is visible) but the value is never written to the log.</summary>
    private static readonly HashSet<string> RedactedProperties = ["PasswordHash"];

    private const string Redacted = "[redacted]";

    private readonly ConditionalWeakTable<DbContext, PendingAudit> _pending = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context && Prepare(context) is { } pending && context.Database.CurrentTransaction is null)
        {
            pending.OwnedTransaction = context.Database.BeginTransaction();
        }

        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context && Prepare(context) is { } pending && context.Database.CurrentTransaction is null)
        {
            pending.OwnedTransaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context && _pending.TryGetValue(context, out var pending))
        {
            _pending.Remove(context);
            try
            {
                context.Set<AuditLog>().AddRange(BuildAuditLogs(pending));
                context.SaveChanges();
                pending.OwnedTransaction?.Commit();
            }
            finally
            {
                pending.OwnedTransaction?.Dispose();
            }
        }

        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context && _pending.TryGetValue(context, out var pending))
        {
            _pending.Remove(context);
            try
            {
                context.Set<AuditLog>().AddRange(BuildAuditLogs(pending));
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                if (pending.OwnedTransaction is not null)
                {
                    await pending.OwnedTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                if (pending.OwnedTransaction is not null)
                {
                    await pending.OwnedTransaction.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context && _pending.TryGetValue(context, out var pending))
        {
            _pending.Remove(context);
            pending.OwnedTransaction?.Dispose(); // disposing an uncommitted transaction rolls it back
        }
    }

    public override async Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context && _pending.TryGetValue(context, out var pending))
        {
            _pending.Remove(context);
            if (pending.OwnedTransaction is not null)
            {
                await pending.OwnedTransaction.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Applies stamps and delete rules; returns the pending audit entries, or null when nothing is audited.</summary>
    private PendingAudit? Prepare(DbContext context)
    {
        if (_pending.TryGetValue(context, out _))
        {
            // Re-entrant save (the audit rows themselves): nothing else to stamp.
            return null;
        }

        var now = clock.UtcNow;
        var userId = currentUser.UserId;
        var pending = new PendingAudit();

        foreach (var entry in context.ChangeTracker.Entries().ToList())
        {
            if (entry.Entity is IAppendOnly && entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    $"{entry.Metadata.ClrType.Name} rows are append-only and cannot be changed or deleted. Record a new, reversing entry instead.");
            }

            if (entry.State == EntityState.Deleted)
            {
                ApplyDeleteRules(entry, now, userId);
            }

            if (entry.Entity is IConcurrencyVersioned versioned && entry.State is EntityState.Added or EntityState.Modified)
            {
                versioned.Version = Guid.NewGuid();
            }

            if (entry.Entity is not IAuditable auditable)
            {
                continue;
            }

            switch (entry.State)
            {
                case EntityState.Added:
                    auditable.CreatedAt = now;
                    auditable.CreatedById = userId;
                    auditable.UpdatedAt = null;
                    auditable.UpdatedById = null;
                    pending.Entries.Add(Capture(entry, AuditAction.Create));
                    break;

                case EntityState.Modified:
                    entry.Property(nameof(IAuditable.CreatedAt)).IsModified = false;
                    entry.Property(nameof(IAuditable.CreatedById)).IsModified = false;
                    if (HasAuditedChanges(entry))
                    {
                        auditable.UpdatedAt = now;
                        auditable.UpdatedById = userId;
                        pending.Entries.Add(Capture(entry, IsSoftDeleteTransition(entry) ? AuditAction.SoftDelete : AuditAction.Update));
                    }

                    break;

                case EntityState.Deleted:
                    pending.Entries.Add(Capture(entry, AuditAction.Delete));
                    break;
            }
        }

        if (pending.Entries.Count == 0)
        {
            return null;
        }

        _pending.Add(context, pending);
        return pending;
    }

    private static void ApplyDeleteRules(EntityEntry entry, DateTime now, string? userId)
    {
        if (entry.Entity is IFinancialRecord)
        {
            throw new InvalidOperationException(
                $"{entry.Metadata.ClrType.Name} is a financial record and cannot be deleted. Cancel, void or reverse it through its workflow instead.");
        }

        if (entry.Entity is ISoftDeletable softDeletable)
        {
            entry.State = EntityState.Modified;
            softDeletable.IsDeleted = true;
            softDeletable.DeletedAt = now;
            softDeletable.DeletedById = userId;
        }
    }

    private static bool IsSoftDeleteTransition(EntityEntry entry) =>
        entry.Entity is ISoftDeletable
        && entry.Property(nameof(ISoftDeletable.IsDeleted)) is { IsModified: true, OriginalValue: false, CurrentValue: true };

    private static bool HasAuditedChanges(EntityEntry entry) =>
        entry.Properties.Any(p => IsChanged(p) && !NonAuditedProperties.Contains(p.Metadata.Name));

    /// <summary>
    /// A property counts as changed only when its value differs. Some callers (e.g. Identity's user store)
    /// mark every property as modified on update; those unchanged values must not appear in the audit log.
    /// </summary>
    private static bool IsChanged(PropertyEntry property) =>
        property.IsModified && !ValuesEqual(property.OriginalValue, property.CurrentValue);

    private static bool ValuesEqual(object? a, object? b) =>
        a is byte[] left && b is byte[] right ? left.AsSpan().SequenceEqual(right) : Equals(a, b);

    private static PendingEntry Capture(EntityEntry entry, AuditAction action)
    {
        Dictionary<string, object?>? oldValues = null;
        Dictionary<string, object?>? newValues = null;

        foreach (var property in entry.Properties)
        {
            var name = property.Metadata.Name;
            if (NonAuditedProperties.Contains(name) || property.IsTemporary)
            {
                continue;
            }

            switch (action)
            {
                case AuditAction.Create:
                    (newValues ??= [])[name] = Value(name, property.CurrentValue);
                    break;
                case AuditAction.Delete:
                    (oldValues ??= [])[name] = Value(name, property.OriginalValue);
                    break;
                default:
                    if (IsChanged(property))
                    {
                        (oldValues ??= [])[name] = Value(name, property.OriginalValue);
                        (newValues ??= [])[name] = Value(name, property.CurrentValue);
                    }

                    break;
            }
        }

        return new PendingEntry(
            entry,
            action,
            entry.Metadata.ClrType.Name,
            HasTemporaryKey(entry) ? null : KeyOf(entry),
            oldValues is null ? null : JsonSerializer.Serialize(oldValues, JsonOptions),
            newValues is null ? null : JsonSerializer.Serialize(newValues, JsonOptions));
    }

    private List<AuditLog> BuildAuditLogs(PendingAudit pending)
    {
        var now = clock.UtcNow;
        return pending.Entries.Select(e => new AuditLog
        {
            UserId = currentUser.UserId,
            UserName = currentUser.UserName,
            Action = e.Action,
            EntityName = e.EntityName,
            EntityId = e.EntityId ?? KeyOf(e.Entry), // generated keys are known only after the save
            OldValues = e.OldValues,
            NewValues = e.Action == AuditAction.Create && e.EntityId is null ? WithKey(e) : e.NewValues,
            IpAddress = requestContext.IpAddress,
            CorrelationId = requestContext.CorrelationId,
            CreatedAt = now,
        }).ToList();
    }

    private static string? WithKey(PendingEntry e)
    {
        // Re-capture so the generated key appears in the "created" snapshot.
        var values = e.Entry.Properties
            .Where(p => !NonAuditedProperties.Contains(p.Metadata.Name))
            .ToDictionary(p => p.Metadata.Name, p => Value(p.Metadata.Name, p.CurrentValue));
        return JsonSerializer.Serialize(values, JsonOptions);
    }

    private static object? Value(string propertyName, object? value) =>
        value is not null && RedactedProperties.Contains(propertyName) ? Redacted : value;

    private static bool HasTemporaryKey(EntityEntry entry) =>
        entry.Metadata.FindPrimaryKey()?.Properties.Any(p => entry.Property(p.Name).IsTemporary) ?? false;

    private static string KeyOf(EntityEntry entry)
    {
        var key = entry.Metadata.FindPrimaryKey()
            ?? throw new InvalidOperationException($"{entry.Metadata.ClrType.Name} has no primary key and cannot be audited.");
        return string.Join(",", key.Properties.Select(p => Convert.ToString(entry.Property(p.Name).CurrentValue, System.Globalization.CultureInfo.InvariantCulture)));
    }

    private sealed class PendingAudit
    {
        public List<PendingEntry> Entries { get; } = [];

        public IDbContextTransaction? OwnedTransaction { get; set; }
    }

    private sealed record PendingEntry(
        EntityEntry Entry,
        AuditAction Action,
        string EntityName,
        string? EntityId,
        string? OldValues,
        string? NewValues);
}
