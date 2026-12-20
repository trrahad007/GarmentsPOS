using System.Globalization;
using GarmentsPOS.Application.Common.Time;

namespace GarmentsPOS.Web.Formatting;

/// <summary>
/// The shared date filter (DSH-01) for dashboards and reports: a preset (resolved in Dhaka business days by
/// <see cref="IBusinessCalendar"/>) or chosen dates. <see cref="Range"/> is what the page actually shows.
/// </summary>
public sealed record DateRangeFilter(DateRangePreset Preset, DateRange? Range, string IdPrefix = "dr")
{
    public static IReadOnlyList<(DateRangePreset Value, string Text)> Presets { get; } =
    [
        (DateRangePreset.Today, "Today"),
        (DateRangePreset.Yesterday, "Yesterday"),
        (DateRangePreset.Last7Days, "Last 7 days"),
        (DateRangePreset.Last30Days, "Last 30 days"),
        (DateRangePreset.ThisMonth, "This month"),
        (DateRangePreset.PreviousMonth, "Previous month"),
        (DateRangePreset.Custom, "Choose dates"),
    ];

    public static string Describe(DateRange range) => range.From == range.To
        ? range.From.ToString("d MMM yyyy", CultureInfo.InvariantCulture)
        : $"{range.From.ToString("d MMM yyyy", CultureInfo.InvariantCulture)} – {range.To.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}";
}
