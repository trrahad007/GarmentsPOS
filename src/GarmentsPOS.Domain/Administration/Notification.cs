namespace GarmentsPOS.Domain.Administration;

public enum NotificationSeverity
{
    Info,
    Success,
    Warning,
    Danger,
}

/// <summary>
/// An in-app message for one user. Messages for a role are expanded to one row per active user at the time they
/// are sent, so each person has their own read state. Written in the same transaction as the event it reports.
/// </summary>
public sealed class Notification
{
    public const int TitleLength = 150;
    public const int MessageLength = 500;
    public const int LinkLength = 300;

    public long Id { get; set; }

    public required string UserId { get; set; }

    /// <summary>The audience the message was sent to (e.g. "Manager"), when it went to a role.</summary>
    public string? Role { get; set; }

    public required string Title { get; set; }

    public required string Message { get; set; }

    /// <summary>App-relative link to the record, e.g. /Purchasing/Orders/12.</summary>
    public string? Link { get; set; }

    public NotificationSeverity Severity { get; set; }

    public bool IsRead { get; set; }

    public DateTime? ReadAt { get; set; }

    public DateTime CreatedAt { get; set; }
}
