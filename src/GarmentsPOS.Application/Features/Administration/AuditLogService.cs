using System.Text.Json;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.People;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Administration;

/// <summary>
/// Reads the audit log (SYS-01). <c>audit.view.all</c> sees every entry; <c>audit.view.business</c> (managers) sees
/// only business records: catalog, stock, purchasing, sales, finance, customers and suppliers. User accounts,
/// roles, employees and settings stay with administrators. The log is append-only: nothing here changes it.
/// </summary>
public sealed class AuditLogService(IApplicationDbContext db, ICurrentUser currentUser, IBusinessCalendar calendar)
{
    private const int MaxChangedFieldsInList = 4;

    private static readonly string[] BusinessNamespaces =
    [
        "GarmentsPOS.Domain.Catalog", "GarmentsPOS.Domain.Inventory", "GarmentsPOS.Domain.Purchasing",
        "GarmentsPOS.Domain.Sales", "GarmentsPOS.Domain.Finance",
    ];

    /// <summary>Entity names a business-only viewer may see: an allowlist, so new administrative types stay hidden by default.</summary>
    public static IReadOnlyList<string> BusinessEntityNames { get; } = typeof(DomainAssembly).Assembly.GetTypes()
        .Where(t => t is { IsClass: true, IsAbstract: false } && !t.IsNested
            && (BusinessNamespaces.Contains(t.Namespace) || t == typeof(Customer) || t == typeof(Supplier)))
        .Select(t => t.Name)
        .Order(StringComparer.Ordinal)
        .ToArray();

    private bool CanViewAll => currentUser.HasPermission(Permissions.Administration.AuditViewAll);

    private bool CanView => CanViewAll || currentUser.HasPermission(Permissions.Administration.AuditViewBusiness);

    /// <summary>Entries the user may see, newest first; empty without an audit permission.</summary>
    public async Task<PagedResult<AuditLogRow>> ListAsync(AuditLogQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!CanView)
        {
            return new PagedResult<AuditLogRow>([], 1, PageRequest.DefaultPageSize, 0);
        }

        var logs = Visible();
        if (!string.IsNullOrWhiteSpace(query.Entity))
        {
            var entity = query.Entity.Trim();
            logs = logs.Where(a => a.EntityName == entity);
        }

        if (!string.IsNullOrWhiteSpace(query.EntityId))
        {
            var entityId = query.EntityId.Trim();
            logs = logs.Where(a => a.EntityId == entityId);
        }

        if (query.Action is { } action)
        {
            logs = logs.Where(a => a.Action == action);
        }

        if (!string.IsNullOrWhiteSpace(query.User))
        {
            var user = query.User.Trim();
            logs = logs.Where(a => a.UserName != null && a.UserName.Contains(user));
        }

        var (from, to) = DateFilter.Ordered(query.From, query.To);
        if (from is { } fromDate)
        {
            var startUtc = calendar.ToUtcRange(new DateRange(fromDate, fromDate)).StartUtc;
            logs = logs.Where(a => a.CreatedAt >= startUtc);
        }

        if (to is { } toDate)
        {
            var endUtc = calendar.ToUtcRange(new DateRange(toDate, toDate)).EndUtcExclusive;
            logs = logs.Where(a => a.CreatedAt < endUtc);
        }

        var page = await logs.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
            .Select(a => new { a.Id, a.CreatedAt, a.UserName, a.Action, a.EntityName, a.EntityId, a.OldValues, a.NewValues })
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);

        return new PagedResult<AuditLogRow>(
            page.Items.Select(a => new AuditLogRow(a.Id, calendar.ToLocalTime(a.CreatedAt), a.UserName, a.Action, a.EntityName, a.EntityId,
                Fields(a.Action == AuditAction.Delete ? a.OldValues : a.NewValues ?? a.OldValues).Take(MaxChangedFieldsInList).ToList())).ToList(),
            page.Page, page.PageSize, page.TotalCount);
    }

    /// <summary>One entry with every changed value; null if it doesn't exist or the user may not see it.</summary>
    public async Task<AuditLogDetails?> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        if (!CanView)
        {
            return null;
        }

        var log = await Visible().Where(a => a.Id == id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (log is null)
        {
            return null;
        }

        var oldValues = Values(log.OldValues);
        var newValues = Values(log.NewValues);
        var changes = oldValues.Keys.Union(newValues.Keys, StringComparer.Ordinal)
            .Select(field => new AuditChange(field, oldValues.GetValueOrDefault(field), newValues.GetValueOrDefault(field)))
            .ToList();
        return new AuditLogDetails(log.Id, calendar.ToLocalTime(log.CreatedAt), log.UserName, log.Action, log.EntityName, log.EntityId,
            log.IpAddress, log.CorrelationId, changes);
    }

    /// <summary>Record types that appear in the log and the user may filter by.</summary>
    public async Task<IReadOnlyList<string>> EntityNamesAsync(CancellationToken cancellationToken = default) =>
        !CanView
            ? []
            : await Visible().Select(a => a.EntityName).Distinct().OrderBy(n => n).ToListAsync(cancellationToken).ConfigureAwait(false);

    private IQueryable<AuditLog> Visible()
    {
        var logs = db.AuditLogs.AsNoTracking();
        if (!CanViewAll)
        {
            var allowed = BusinessEntityNames;
            logs = logs.Where(a => allowed.Contains(a.EntityName));
        }

        return logs;
    }

    /// <summary>Field names for the list summary; the key is left out (the row already names the record).</summary>
    private static IEnumerable<string> Fields(string? json) => Values(json).Keys.Where(k => k != "Id");

    /// <summary>The JSON object's values as display text (strings unquoted, null as "—"-ready null).</summary>
    private static Dictionary<string, string?> Values(string? json)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json))
        {
            return values;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return values;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                values[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.Null => null,
                    JsonValueKind.String => property.Value.GetString(),
                    _ => property.Value.GetRawText(),
                };
            }
        }
        catch (JsonException)
        {
            values["(unreadable)"] = json;
        }

        return values;
    }
}
