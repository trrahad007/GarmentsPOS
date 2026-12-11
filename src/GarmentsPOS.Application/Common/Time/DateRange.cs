namespace GarmentsPOS.Application.Common.Time;

/// <summary>An inclusive range of business dates.</summary>
public readonly record struct DateRange(DateOnly From, DateOnly To)
{
    public int Days => To.DayNumber - From.DayNumber + 1;
}

/// <summary>A half-open UTC interval [<see cref="StartUtc"/>, <see cref="EndUtcExclusive"/>) for database filters.</summary>
public readonly record struct UtcRange(DateTime StartUtc, DateTime EndUtcExclusive);
