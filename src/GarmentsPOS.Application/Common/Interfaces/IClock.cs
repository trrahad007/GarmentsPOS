namespace GarmentsPOS.Application.Common.Interfaces;

/// <summary>Source of the current time. Business code uses this instead of <see cref="DateTime.UtcNow"/> so tests can control time.</summary>
public interface IClock
{
    /// <summary>The current instant, as a UTC <see cref="DateTime"/> (Kind = Utc).</summary>
    DateTime UtcNow { get; }
}
