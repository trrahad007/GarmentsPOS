using GarmentsPOS.Application.Common.Interfaces;

namespace GarmentsPOS.IntegrationTests.Support;

internal sealed class FixedClock(DateTime utcNow) : IClock
{
    public DateTime UtcNow { get; } = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
}

/// <summary>A non-HTTP caller such as a seeder or test setup.</summary>
internal sealed class SystemUser(string? userId = null, string? userName = "system") : ICurrentUser
{
    public bool IsAuthenticated => userId is not null;

    public string? UserId => userId;

    public string? UserName => userName;

    public int? EmployeeId => null;

    public int? SupplierId => null;

    public bool HasPermission(string permission) => false;
}

internal sealed class NoRequest : IRequestContext
{
    public string? IpAddress => null;

    public string? CorrelationId => null;

    public string? UserAgent => null;
}

/// <summary>
/// The user of the current async flow: tests running several "tills" at once set <see cref="Current"/> inside each
/// task, so each parallel operation acts as its own cashier. Outside such a task it is the anonymous system user.
/// </summary>
internal sealed class AmbientUser : ICurrentUser
{
    private static readonly AsyncLocal<StaffUser?> CurrentUser = new();

    public static StaffUser? Current
    {
        get => CurrentUser.Value;
        set => CurrentUser.Value = value;
    }

    public bool IsAuthenticated => Current is not null;

    public string? UserId => Current?.UserId;

    public string? UserName => Current?.UserId;

    public int? EmployeeId => Current?.EmployeeId;

    public int? SupplierId => null;

    public bool HasPermission(string permission) => Current?.Permissions.Contains(permission) ?? false;
}

/// <summary>A staff login for <see cref="AmbientUser"/>: who, which employee, and the role's permissions.</summary>
internal sealed record StaffUser(string UserId, int EmployeeId, IReadOnlySet<string> Permissions);
