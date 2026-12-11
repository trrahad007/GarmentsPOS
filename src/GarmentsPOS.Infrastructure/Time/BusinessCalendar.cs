using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Time;

namespace GarmentsPOS.Infrastructure.Time;

/// <summary>Business-date calculations in the shop's time zone (Asia/Dhaka by default).</summary>
public sealed class BusinessCalendar(IClock clock, TimeZoneInfo timeZone) : IBusinessCalendar
{
    public const string DefaultTimeZoneId = "Asia/Dhaka";

    public TimeZoneInfo TimeZone { get; } = timeZone ?? throw new ArgumentNullException(nameof(timeZone));

    public DateOnly Today => ToBusinessDate(clock.UtcNow);

    public DateOnly ToBusinessDate(DateTime utc) => DateOnly.FromDateTime(ToLocalTime(utc));

    public DateTime ToLocalTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(EnsureUtc(utc), TimeZone);

    public UtcRange ToUtcRange(DateRange range)
    {
        if (range.To < range.From)
        {
            throw new ArgumentException("The range ends before it starts.", nameof(range));
        }

        return new UtcRange(StartOfDayUtc(range.From), StartOfDayUtc(range.To.AddDays(1)));
    }

    public DateRange Resolve(DateRangePreset preset, DateOnly? customFrom = null, DateOnly? customTo = null)
    {
        var today = Today;
        var firstOfMonth = new DateOnly(today.Year, today.Month, 1);

        return preset switch
        {
            DateRangePreset.Today => new DateRange(today, today),
            DateRangePreset.Yesterday => new DateRange(today.AddDays(-1), today.AddDays(-1)),
            DateRangePreset.Last7Days => new DateRange(today.AddDays(-6), today),
            DateRangePreset.Last30Days => new DateRange(today.AddDays(-29), today),
            DateRangePreset.ThisMonth => new DateRange(firstOfMonth, today),
            DateRangePreset.PreviousMonth => new DateRange(firstOfMonth.AddMonths(-1), firstOfMonth.AddDays(-1)),
            DateRangePreset.Custom => ResolveCustom(customFrom, customTo),
            _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unknown date range preset."),
        };
    }

    /// <summary>Finds a time zone by IANA id, falling back to the Windows id for Bangladesh.</summary>
    public static TimeZoneInfo FindTimeZone(string? timeZoneId)
    {
        var id = string.IsNullOrWhiteSpace(timeZoneId) ? DefaultTimeZoneId : timeZoneId;
        if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
        {
            return zone;
        }

        if (id == DefaultTimeZoneId && TimeZoneInfo.TryFindSystemTimeZoneById("Bangladesh Standard Time", out zone))
        {
            return zone;
        }

        throw new InvalidOperationException($"Time zone '{id}' was not found on this server.");
    }

    private static DateRange ResolveCustom(DateOnly? from, DateOnly? to)
    {
        if (from is null || to is null)
        {
            throw new ArgumentException("A custom range needs both a start and an end date.");
        }

        if (to < from)
        {
            throw new ArgumentException("The end date must be on or after the start date.");
        }

        return new DateRange(from.Value, to.Value);
    }

    private DateTime StartOfDayUtc(DateOnly date) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), TimeZone);

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
