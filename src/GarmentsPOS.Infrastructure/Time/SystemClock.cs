using GarmentsPOS.Application.Common.Interfaces;

namespace GarmentsPOS.Infrastructure.Time;

/// <summary>Production clock backed by <see cref="TimeProvider"/>.</summary>
public sealed class SystemClock(TimeProvider timeProvider) : IClock
{
    public DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;
}
