using GarmentsPOS.Application.Common.Interfaces;

namespace GarmentsPOS.UnitTests.Support;

internal sealed class FakeClock(DateTime utcNow) : IClock
{
    public DateTime UtcNow { get; set; } = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
}

internal sealed class FakeCurrentUser(string? userId = "user-1", string? userName = "tester") : ICurrentUser
{
    public bool IsAuthenticated => UserId is not null;

    public string? UserId { get; set; } = userId;

    public string? UserName { get; set; } = userName;

    public int? EmployeeId { get; set; }

    public int? SupplierId { get; set; }

    public HashSet<string> Permissions { get; } = [];

    public bool HasPermission(string permission) => Permissions.Contains(permission);
}

internal sealed class FakeRequestContext : IRequestContext
{
    public string? IpAddress { get; set; } = "127.0.0.1";

    public string? CorrelationId { get; set; } = "corr-1";

    public string? UserAgent { get; set; } = "unit-test";
}
