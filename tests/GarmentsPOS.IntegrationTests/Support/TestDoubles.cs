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
