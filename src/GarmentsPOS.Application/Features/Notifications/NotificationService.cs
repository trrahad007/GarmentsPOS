using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Domain.Administration;

namespace GarmentsPOS.Application.Features.Notifications;

public sealed record NotificationMessage(string Title, string Message, string? Link = null, NotificationSeverity Severity = NotificationSeverity.Info);

/// <summary>
/// Queues in-app notifications (docs/BUSINESS_WORKFLOWS.md §8). Rows are only added to the context: the caller saves
/// them together with the change they report, so a rolled-back action sends nothing. The person who caused the
/// event is never notified about it. Reading and marking as read is SYS-02.
/// </summary>
public sealed class NotificationService(IApplicationDbContext db, IUserDirectory directory, IClock clock, ICurrentUser currentUser)
{
    public async Task QueueForRoleAsync(string role, NotificationMessage message, CancellationToken cancellationToken = default)
    {
        var userIds = await directory.ActiveUserIdsInRoleAsync(role, cancellationToken).ConfigureAwait(false);
        Queue(userIds, message, role);
    }

    public async Task QueueForSupplierAsync(int supplierId, NotificationMessage message, CancellationToken cancellationToken = default)
    {
        var userIds = await directory.ActiveUserIdsForSupplierAsync(supplierId, cancellationToken).ConfigureAwait(false);
        Queue(userIds, message, role: null);
    }

    /// <summary>One row per person across several roles and named users (someone in two of them gets one message).</summary>
    public async Task QueueForRolesAndUsersAsync(IEnumerable<string> roles, IEnumerable<string?> userIds, NotificationMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(userIds);
        var recipients = userIds.OfType<string>().ToList();
        foreach (var role in roles)
        {
            recipients.AddRange(await directory.ActiveUserIdsInRoleAsync(role, cancellationToken).ConfigureAwait(false));
        }

        Queue(recipients, message, role: null);
    }

    public void QueueForUser(string? userId, NotificationMessage message)
    {
        if (userId is not null)
        {
            Queue([userId], message, role: null);
        }
    }

    private void Queue(IEnumerable<string> userIds, NotificationMessage message, string? role)
    {
        ArgumentNullException.ThrowIfNull(message);
        var now = clock.UtcNow;
        foreach (var userId in userIds.Distinct(StringComparer.Ordinal).Where(id => id != currentUser.UserId))
        {
            db.Notifications.Add(new Notification
            {
                UserId = userId,
                Role = role,
                Title = Truncate(message.Title, Notification.TitleLength),
                Message = Truncate(message.Message, Notification.MessageLength),
                Link = message.Link,
                Severity = message.Severity,
                CreatedAt = now,
            });
        }
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..(length - 1)] + "…";
}
