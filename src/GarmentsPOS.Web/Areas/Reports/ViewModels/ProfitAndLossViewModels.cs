using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Reports;

namespace GarmentsPOS.Web.Areas.Reports.ViewModels;

public sealed record ProfitAndLossViewModel(ProfitAndLossQuery Query, ProfitAndLossReport? Report, IReadOnlyList<string> Errors);

public static class ReportLabels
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

    public static string Range(DateRange range) => range.From == range.To
        ? range.From.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)
        : $"{range.From.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)} – {range.To.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}";
}
