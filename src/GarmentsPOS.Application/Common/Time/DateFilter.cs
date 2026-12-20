namespace GarmentsPOS.Application.Common.Time;

/// <summary>Helpers for optional from/to date filters on lists.</summary>
public static class DateFilter
{
    /// <summary>Returns the dates in order: a "from" after the "to" is swapped rather than matching nothing.</summary>
    public static (DateOnly? From, DateOnly? To) Ordered(DateOnly? from, DateOnly? to) =>
        from is { } f && to is { } t && f > t ? (t, f) : (from, to);
}
