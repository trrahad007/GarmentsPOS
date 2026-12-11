namespace GarmentsPOS.Application.Common.Time;

/// <summary>
/// Converts between UTC instants and the shop's business dates (Asia/Dhaka by default).
/// "Today's sales" always means the business day in the shop's time zone, whatever the server's zone.
/// </summary>
public interface IBusinessCalendar
{
    TimeZoneInfo TimeZone { get; }

    /// <summary>The current business date.</summary>
    DateOnly Today { get; }

    /// <summary>The business date on which a UTC instant falls.</summary>
    DateOnly ToBusinessDate(DateTime utc);

    /// <summary>A UTC instant expressed in the shop's local time (for display).</summary>
    DateTime ToLocalTime(DateTime utc);

    /// <summary>The UTC interval covering every instant of the given business dates.</summary>
    UtcRange ToUtcRange(DateRange range);

    /// <summary>
    /// Resolves a preset to business dates. <paramref name="customFrom"/> and <paramref name="customTo"/>
    /// are required for <see cref="DateRangePreset.Custom"/> and ignored otherwise.
    /// </summary>
    /// <exception cref="ArgumentException">Custom range is missing a date or ends before it starts.</exception>
    DateRange Resolve(DateRangePreset preset, DateOnly? customFrom = null, DateOnly? customTo = null);
}
