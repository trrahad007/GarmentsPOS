using System.Globalization;

namespace GarmentsPOS.Web.Formatting;

/// <summary>Display formats for amounts in Bangladeshi taka.</summary>
public static class Money
{
    /// <summary>"৳1,250.00"; negative amounts put the minus sign before the currency: "−৳280.00".</summary>
    public static string Format(decimal amount) =>
        (amount < 0m ? "−৳" : "৳") + Math.Abs(amount).ToString("#,##0.00", CultureInfo.InvariantCulture);

    public static string Range(decimal? min, decimal? max) =>
        min is null || max is null ? "—" : min == max ? Format(min.Value) : $"{Format(min.Value)} – {Format(max.Value)}";

    /// <summary>Value for a number input (invariant, two decimals).</summary>
    public static string Input(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}
