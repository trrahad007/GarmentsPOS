using System.Globalization;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Administration;

/// <summary>
/// Reads and saves the business settings (SYS-03), permission <c>settings.business</c> (Admin, Manager). Values are
/// stored invariant-culture in the Settings table and read back through <see cref="AppSettings"/>, so every feature
/// sees the same numbers. Changes are audited like any other row.
/// </summary>
public sealed class SettingsService(IApplicationDbContext db, AppSettings settings, ICurrentUser currentUser)
{
    private bool CanManage => currentUser.HasPermission(Permissions.Administration.SettingsBusiness);

    /// <summary>The current settings, defaults filled in; null without <c>settings.business</c>.</summary>
    public async Task<BusinessSettings?> GetAsync(CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return null;
        }

        var shop = await settings.GetShopProfileAsync(cancellationToken).ConfigureAwait(false);
        var pricing = await settings.GetPricingPolicyAsync(cancellationToken).ConfigureAwait(false);
        var (window, limit) = await settings.GetReturnPolicyAsync(cancellationToken).ConfigureAwait(false);
        return new BusinessSettings
        {
            ShopName = shop.Name, ShopAddress = shop.Address, ShopPhone = shop.Phone, ShopVatRegistration = shop.VatRegistration, InvoiceFooter = shop.InvoiceFooter,
            VatRatePercent = pricing.VatRatePercent,
            MaxDiscountPercent = pricing.MaxDiscountPercent,
            RegisterVarianceThreshold = await settings.GetRegisterVarianceThresholdAsync(cancellationToken).ConfigureAwait(false),
            ReturnWindowDays = window,
            ReturnAutoApproveLimit = limit,
            CancelSameDayOnly = await settings.GetBoolAsync(SaleCancellationService.SameDayOnly, true, cancellationToken).ConfigureAwait(false),
            BlockPurchaseOrderSelfApproval = await settings.GetBoolAsync(AppSettings.BlockPurchaseOrderSelfApproval, false, cancellationToken).ConfigureAwait(false),
        };
    }

    public async Task<Result> SaveAsync(BusinessSettings input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!CanManage)
        {
            return Result.Fail("settings.not_allowed", "You don't have permission to change settings.");
        }

        var shopName = Clean(input.ShopName);
        if (shopName is null || shopName.Length > SettingLimits.ShopNameLength)
        {
            return Result.Fail("settings.shop_name", $"Enter the shop name ({SettingLimits.ShopNameLength} characters or fewer). It's printed on invoices.");
        }

        var address = Clean(input.ShopAddress);
        var phone = Clean(input.ShopPhone);
        var bin = Clean(input.ShopVatRegistration);
        var footer = Clean(input.InvoiceFooter);
        if (address is { Length: > SettingLimits.AddressLength } || phone is { Length: > SettingLimits.PhoneLength }
            || bin is { Length: > SettingLimits.VatRegistrationLength } || footer is { Length: > SettingLimits.FooterLength })
        {
            return Result.Fail("settings.length",
                $"Keep the address and invoice footer to {SettingLimits.AddressLength} characters, and the phone and VAT number to {SettingLimits.PhoneLength}.");
        }

        if (!IsPercent(input.VatRatePercent) || !IsPercent(input.MaxDiscountPercent))
        {
            return Result.Fail("settings.percent", "Enter the VAT rate and discount limit as a percentage from 0 to 100, with at most 2 decimals.");
        }

        if (input.RegisterVarianceThreshold < 0m || input.RegisterVarianceThreshold > SettingLimits.MaxVarianceThreshold || !IsTaka(input.RegisterVarianceThreshold))
        {
            return Result.Fail("settings.variance", "Enter the register variance threshold in taka, from ৳0 up.");
        }

        if (input.ReturnWindowDays is < 0 or > SettingLimits.MaxReturnWindowDays)
        {
            return Result.Fail("settings.return_window", $"The return window must be from 0 to {SettingLimits.MaxReturnWindowDays} days.");
        }

        if (input.ReturnAutoApproveLimit < 0m || input.ReturnAutoApproveLimit > SettingLimits.MaxReturnAutoApproveLimit || !IsTaka(input.ReturnAutoApproveLimit))
        {
            return Result.Fail("settings.return_limit", "Enter the refund limit in taka, from ৳0 up.");
        }

        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [AppSettings.ShopName] = shopName,
            [AppSettings.ShopAddress] = address,
            [AppSettings.ShopPhone] = phone,
            [AppSettings.ShopVatRegistration] = bin,
            [AppSettings.InvoiceFooter] = footer,
            [AppSettings.VatRatePercent] = Number(input.VatRatePercent),
            [AppSettings.MaxDiscountPercent] = Number(input.MaxDiscountPercent),
            [AppSettings.RegisterVarianceThreshold] = Number(input.RegisterVarianceThreshold),
            [AppSettings.ReturnWindowDays] = input.ReturnWindowDays.ToString(CultureInfo.InvariantCulture),
            [AppSettings.ReturnAutoApproveLimit] = Number(input.ReturnAutoApproveLimit),
            [SaleCancellationService.SameDayOnly] = input.CancelSameDayOnly ? "true" : "false",
            [AppSettings.BlockPurchaseOrderSelfApproval] = input.BlockPurchaseOrderSelfApproval ? "true" : "false",
        };

        var keys = values.Keys.ToList();
        var existing = await db.Settings.Where(s => keys.Contains(s.Key)).ToDictionaryAsync(s => s.Key, cancellationToken).ConfigureAwait(false);
        foreach (var (key, value) in values)
        {
            var stored = value ?? string.Empty; // empty text means "not set" for the optional shop details
            if (existing.TryGetValue(key, out var row))
            {
                if (row.Value != stored)
                {
                    row.Value = stored;
                }
            }
            else if (value is not null)
            {
                db.Settings.Add(new Setting { Key = key, Value = stored });
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    private static bool IsPercent(decimal value) => value is >= 0m and <= 100m && decimal.Round(value, 2) == value;

    private static bool IsTaka(decimal value) => decimal.Round(value, 2) == value;

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
