using System.Globalization;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Features.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Common.Settings;

/// <summary>Typed access to the key/value Settings table. Missing keys use their defaults; the settings page is SYS-03.</summary>
public sealed class AppSettings(IApplicationDbContext db)
{
    /// <summary>When true, the person who created or submitted a purchase order can't approve it.</summary>
    public const string BlockPurchaseOrderSelfApproval = "Purchasing.BlockSelfApproval";

    /// <summary>Digits with an optional decimal point: no thousands separators ("7,5" is not 75) and no signs.</summary>
    private const NumberStyles PlainDecimal = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;

    /// <summary>VAT rate in percent, included in selling prices (0–100; default 0 until the shop sets it).</summary>
    public const string VatRatePercent = "Sales.VatRatePercent";

    /// <summary>Largest discount, per line or per invoice, a cashier may give without a manager (0–100; default 10).</summary>
    public const string MaxDiscountPercent = "Sales.MaxDiscountPercent";

    /// <summary>A register closing more than this many taka over or short notifies the managers (default ৳100).</summary>
    public const string RegisterVarianceThreshold = "Sales.RegisterVarianceThreshold";

    public const decimal DefaultRegisterVarianceThreshold = 100m;

    /// <summary>Shop details printed on invoices. Only the name has a default; empty values are left off the invoice.</summary>
    public const string ShopName = "Shop.Name";

    public const string ShopAddress = "Shop.Address";

    public const string ShopPhone = "Shop.Phone";

    /// <summary>The shop's VAT business identification number (BIN), printed when set.</summary>
    public const string ShopVatRegistration = "Shop.VatRegistration";

    /// <summary>A closing line on invoices, e.g. the exchange policy.</summary>
    public const string InvoiceFooter = "Sales.InvoiceFooter";

    public const string DefaultShopName = "GarmentsPOS";

    /// <summary>The shop's details for invoice headers.</summary>
    public async Task<ShopProfile> GetShopProfileAsync(CancellationToken cancellationToken = default)
    {
        string[] keys = [ShopName, ShopAddress, ShopPhone, ShopVatRegistration, InvoiceFooter];
        var values = await db.Settings.AsNoTracking().Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, cancellationToken).ConfigureAwait(false);
        string? Text(string key) => values.GetValueOrDefault(key) is { } v && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        return new ShopProfile(Text(ShopName) ?? DefaultShopName, Text(ShopAddress), Text(ShopPhone), Text(ShopVatRegistration), Text(InvoiceFooter));
    }

    /// <summary>The variance threshold in taka; a missing, unreadable or negative value falls back to the default.</summary>
    public async Task<decimal> GetRegisterVarianceThresholdAsync(CancellationToken cancellationToken = default)
    {
        var value = await db.Settings.AsNoTracking().Where(s => s.Key == RegisterVarianceThreshold).Select(s => s.Value)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return decimal.TryParse(value, PlainDecimal, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0m
            ? parsed
            : DefaultRegisterVarianceThreshold;
    }

    /// <summary>The pricing policy for sales. A missing, unreadable or out-of-range value falls back to its default.</summary>
    public async Task<PricingPolicy> GetPricingPolicyAsync(CancellationToken cancellationToken = default)
    {
        var defaults = PricingPolicy.Default;
        return new PricingPolicy(
            await GetPercentAsync(VatRatePercent, defaults.VatRatePercent, cancellationToken).ConfigureAwait(false),
            await GetPercentAsync(MaxDiscountPercent, defaults.MaxDiscountPercent, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Days after the sale during which a salesperson's return is approved on the spot (default 7).</summary>
    public const string ReturnWindowDays = "Sales.ReturnWindowDays";

    /// <summary>Largest refund approved on the spot; above it a manager decides (default ৳3,000).</summary>
    public const string ReturnAutoApproveLimit = "Sales.ReturnAutoApproveLimit";

    public const int DefaultReturnWindowDays = 7;

    public const decimal DefaultReturnAutoApproveLimit = 3000m;

    /// <summary>The return window and on-the-spot refund limit; unreadable or negative values fall back to the defaults.</summary>
    public async Task<(int WindowDays, decimal AutoApproveLimit)> GetReturnPolicyAsync(CancellationToken cancellationToken = default)
    {
        string[] keys = [ReturnWindowDays, ReturnAutoApproveLimit];
        var values = await db.Settings.AsNoTracking().Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, cancellationToken).ConfigureAwait(false);
        var days = int.TryParse(values.GetValueOrDefault(ReturnWindowDays), NumberStyles.None, CultureInfo.InvariantCulture, out var d) ? d : DefaultReturnWindowDays;
        var limit = decimal.TryParse(values.GetValueOrDefault(ReturnAutoApproveLimit), PlainDecimal, CultureInfo.InvariantCulture, out var l) ? l : DefaultReturnAutoApproveLimit;
        return (days, limit);
    }

    public async Task<bool> GetBoolAsync(string key, bool defaultValue, CancellationToken cancellationToken = default)
    {
        var value = await db.Settings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return bool.TryParse(value, out var parsed) ? parsed : defaultValue;
    }

    private async Task<decimal> GetPercentAsync(string key, decimal defaultValue, CancellationToken cancellationToken)
    {
        var value = await db.Settings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return decimal.TryParse(value, PlainDecimal, CultureInfo.InvariantCulture, out var parsed) && parsed is >= 0m and <= 100m
            ? parsed
            : defaultValue;
    }
}

/// <summary>The shop as printed on invoices.</summary>
public sealed record ShopProfile(string Name, string? Address, string? Phone, string? VatRegistration, string? InvoiceFooter);
