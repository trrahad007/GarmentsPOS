using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Domain.Administration;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Notifications;

public sealed record NotificationRow(long Id, string Title, string Message, string? Link, NotificationSeverity Severity, bool IsRead, DateTime CreatedAtLocal);

public sealed record NotificationSummary(int Unread, IReadOnlyList<NotificationRow> Latest);

/// <summary>
/// The signed-in user's own notifications (SYS-02). Every query is filtered by the current user's id, so one user
/// can never read or mark another's: an id that isn't theirs behaves as if it doesn't exist.
/// </summary>
public sealed class NotificationInbox(IApplicationDbContext db, ICurrentUser currentUser, IBusinessCalendar calendar, IClock clock)
{
    public const int LatestCount = 6;

    public async Task<NotificationSummary> SummaryAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } me)
        {
            return new NotificationSummary(0, []);
        }

        var unread = await db.Notifications.CountAsync(n => n.UserId == me && !n.IsRead, cancellationToken).ConfigureAwait(false);
        var latest = await Mine(me).OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Take(LatestCount)
            .Select(n => new { n.Id, n.Title, n.Message, n.Link, n.Severity, n.IsRead, n.CreatedAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new NotificationSummary(unread, latest.Select(n => new NotificationRow(n.Id, n.Title, n.Message, SafeLink(n.Link), n.Severity, n.IsRead, calendar.ToLocalTime(n.CreatedAt))).ToList());
    }

    public async Task<int> UnreadCountAsync(CancellationToken cancellationToken = default) =>
        currentUser.UserId is { } me
            ? await db.Notifications.CountAsync(n => n.UserId == me && !n.IsRead, cancellationToken).ConfigureAwait(false)
            : 0;

    public async Task<PagedResult<NotificationRow>> ListAsync(bool unreadOnly, int? page, CancellationToken cancellationToken = default)
    {
        var me = currentUser.UserId ?? string.Empty;
        var query = Mine(me);
        if (unreadOnly)
        {
            query = query.Where(n => !n.IsRead);
        }

        var result = await query.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Select(n => new { n.Id, n.Title, n.Message, n.Link, n.Severity, n.IsRead, n.CreatedAt })
            .ToPagedResultAsync(new PageRequest(page, null), cancellationToken).ConfigureAwait(false);
        return new PagedResult<NotificationRow>(
            result.Items.Select(n => new NotificationRow(n.Id, n.Title, n.Message, SafeLink(n.Link), n.Severity, n.IsRead, calendar.ToLocalTime(n.CreatedAt))).ToList(),
            result.Page, result.PageSize, result.TotalCount);
    }

    /// <summary>Marks one of the user's notifications read and returns where it points (null: no link). False if it isn't theirs.</summary>
    public async Task<(bool Found, string? Link)> OpenAsync(long id, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } me)
        {
            return (false, null);
        }

        var link = await Mine(me).Where(n => n.Id == id).Select(n => new { n.Link }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (link is null)
        {
            return (false, null);
        }

        await MarkAsync(db.Notifications.Where(n => n.Id == id && n.UserId == me), cancellationToken).ConfigureAwait(false);
        return (true, SafeLink(link.Link));
    }

    /// <summary>Marks one of the user's notifications read. False if it isn't theirs (or doesn't exist).</summary>
    public async Task<bool> MarkReadAsync(long id, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } me || !await db.Notifications.AnyAsync(n => n.Id == id && n.UserId == me, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await MarkAsync(db.Notifications.Where(n => n.Id == id && n.UserId == me), cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<int> MarkAllReadAsync(CancellationToken cancellationToken = default) =>
        currentUser.UserId is { } me ? await MarkAsync(db.Notifications.Where(n => n.UserId == me), cancellationToken).ConfigureAwait(false) : 0;

    /// <summary>
    /// Only app-relative paths ("/Purchasing/Orders/12") are followed, never another site or a protocol-relative
    /// "//host" path, so a stored link can't send the user elsewhere.
    /// </summary>
    public static string? SafeLink(string? link) =>
        link is { Length: > 1 } && link[0] == '/' && link[1] != '/' && link[1] != '\\' && !link.Contains("://", StringComparison.Ordinal)
            ? link
            : null;

    private IQueryable<Notification> Mine(string userId) => db.Notifications.AsNoTracking().Where(n => n.UserId == userId);

    // Read state isn't audited: a bulk update without loading rows.
    private Task<int> MarkAsync(IQueryable<Notification> notifications, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        return notifications.Where(n => !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true).SetProperty(n => n.ReadAt, now), cancellationToken);
    }
}
