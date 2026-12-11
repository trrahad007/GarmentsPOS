using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Infrastructure.Time;
using GarmentsPOS.UnitTests.Support;

namespace GarmentsPOS.UnitTests.Time;

public sealed class BusinessCalendarTests
{
    private static readonly TimeZoneInfo Dhaka = BusinessCalendar.FindTimeZone("Asia/Dhaka");

    private static BusinessCalendar At(int year, int month, int day, int hourUtc, int minuteUtc = 0) =>
        new(new FakeClock(new DateTime(year, month, day, hourUtc, minuteUtc, 0, DateTimeKind.Utc)), Dhaka);

    [Fact]
    public void Default_time_zone_is_UTC_plus_six()
    {
        Assert.Equal(TimeSpan.FromHours(6), Dhaka.BaseUtcOffset);
    }

    [Theory]
    [InlineData(17, 59, 11)] // 23:59 in Dhaka → still the 11th
    [InlineData(18, 0, 12)]  // 00:00 in Dhaka → the 12th
    public void Today_follows_the_Dhaka_day_boundary(int hourUtc, int minuteUtc, int expectedDay)
    {
        var calendar = At(2026, 12, 11, hourUtc, minuteUtc);

        Assert.Equal(new DateOnly(2026, 12, expectedDay), calendar.Today);
    }

    [Fact]
    public void A_business_day_maps_to_a_half_open_UTC_interval()
    {
        var calendar = At(2026, 12, 11, 6);
        var day = new DateOnly(2026, 12, 11);

        var range = calendar.ToUtcRange(new DateRange(day, day));

        Assert.Equal(new DateTime(2026, 12, 10, 18, 0, 0, DateTimeKind.Utc), range.StartUtc);
        Assert.Equal(new DateTime(2026, 12, 11, 18, 0, 0, DateTimeKind.Utc), range.EndUtcExclusive);
        Assert.Equal(DateTimeKind.Utc, range.StartUtc.Kind);
    }

    [Theory]
    [InlineData(DateRangePreset.Today, "2026-12-11", "2026-12-11")]
    [InlineData(DateRangePreset.Yesterday, "2026-12-10", "2026-12-10")]
    [InlineData(DateRangePreset.Last7Days, "2026-12-05", "2026-12-11")]
    [InlineData(DateRangePreset.Last30Days, "2026-11-12", "2026-12-11")]
    [InlineData(DateRangePreset.ThisMonth, "2026-12-01", "2026-12-11")]
    [InlineData(DateRangePreset.PreviousMonth, "2026-11-01", "2026-11-30")]
    public void Presets_resolve_to_inclusive_business_dates(DateRangePreset preset, string from, string to)
    {
        var calendar = At(2026, 12, 11, 6);

        var range = calendar.Resolve(preset);

        Assert.Equal(new DateRange(DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture)), range);
    }

    [Fact]
    public void Previous_month_in_January_is_December_of_the_previous_year()
    {
        var calendar = At(2027, 1, 3, 6);

        Assert.Equal(new DateRange(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), calendar.Resolve(DateRangePreset.PreviousMonth));
    }

    [Fact]
    public void Custom_range_is_validated()
    {
        var calendar = At(2026, 12, 11, 6);
        var from = new DateOnly(2026, 12, 1);
        var to = new DateOnly(2026, 12, 5);

        Assert.Equal(new DateRange(from, to), calendar.Resolve(DateRangePreset.Custom, from, to));
        Assert.Throws<ArgumentException>(() => calendar.Resolve(DateRangePreset.Custom, to, from));
        Assert.Throws<ArgumentException>(() => calendar.Resolve(DateRangePreset.Custom, from, null));
    }

    [Fact]
    public void Local_display_time_is_UTC_plus_six()
    {
        var calendar = At(2026, 12, 11, 6);

        Assert.Equal(new DateTime(2026, 12, 11, 12, 0, 0), calendar.ToLocalTime(new DateTime(2026, 12, 11, 6, 0, 0, DateTimeKind.Utc)));
    }
}
