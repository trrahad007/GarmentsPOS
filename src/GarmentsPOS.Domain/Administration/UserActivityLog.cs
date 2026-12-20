namespace GarmentsPOS.Domain.Administration;

/// <summary>Append-only security log of sign-in activity (admin "recent user activity").</summary>
public sealed class UserActivityLog
{
    public long Id { get; set; }

    /// <summary>Null when the login name did not match any user.</summary>
    public string? UserId { get; set; }

    /// <summary>The user name, or the login name that was attempted.</summary>
    public string? UserName { get; set; }

    public UserActivity Activity { get; set; }

    public string? IpAddress { get; set; }

    public string? UserAgent { get; set; }

    public DateTime CreatedAt { get; set; }
}

public enum UserActivity
{
    LoginSucceeded,
    LoginFailed,
    LoginBlockedInactive,
    LockedOut,
    Logout,
    PasswordChanged,
    PasswordReset,
}
