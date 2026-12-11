namespace GarmentsPOS.Application.Common.Time;

/// <summary>Date filters offered on dashboards and reports (docs/BUSINESS_WORKFLOWS.md §9).</summary>
public enum DateRangePreset
{
    Today,
    Yesterday,
    Last7Days,
    Last30Days,
    ThisMonth,
    PreviousMonth,
    Custom,
}
