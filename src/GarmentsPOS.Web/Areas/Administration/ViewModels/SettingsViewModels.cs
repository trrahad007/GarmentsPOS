using System.ComponentModel.DataAnnotations;
using GarmentsPOS.Application.Features.Administration;

namespace GarmentsPOS.Web.Areas.Administration.ViewModels;

public sealed class SettingsFormViewModel
{
    [Required(ErrorMessage = "Enter the shop name.")]
    [StringLength(SettingLimits.ShopNameLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Shop name")]
    public string ShopName { get; set; } = string.Empty;

    [StringLength(SettingLimits.AddressLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Address")]
    public string? ShopAddress { get; set; }

    [StringLength(SettingLimits.PhoneLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Phone")]
    public string? ShopPhone { get; set; }

    [StringLength(SettingLimits.VatRegistrationLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "VAT registration (BIN)")]
    public string? ShopVatRegistration { get; set; }

    [StringLength(SettingLimits.FooterLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Invoice footer")]
    public string? InvoiceFooter { get; set; }

    [Range(0, 100, ErrorMessage = "Use a percentage from {1} to {2}.")]
    [Display(Name = "VAT rate (%)")]
    public decimal VatRatePercent { get; set; }

    [Range(0, 100, ErrorMessage = "Use a percentage from {1} to {2}.")]
    [Display(Name = "Discount limit without a manager (%)")]
    public decimal MaxDiscountPercent { get; set; }

    [Range(0, 1_000_000, ErrorMessage = "Use an amount from ৳{1} to ৳{2}.")]
    [Display(Name = "Register variance alert (৳)")]
    public decimal RegisterVarianceThreshold { get; set; }

    [Range(0, SettingLimits.MaxReturnWindowDays, ErrorMessage = "Use {1} to {2} days.")]
    [Display(Name = "Return window (days)")]
    public int ReturnWindowDays { get; set; }

    [Range(0, 10_000_000, ErrorMessage = "Use an amount from ৳{1} to ৳{2}.")]
    [Display(Name = "Refund limit without a manager (৳)")]
    public decimal ReturnAutoApproveLimit { get; set; }

    [Display(Name = "Only today's sales can be cancelled")]
    public bool CancelSameDayOnly { get; set; }

    [Display(Name = "The person who raises a purchase order or return can't approve it")]
    public bool BlockPurchaseOrderSelfApproval { get; set; }

    public BusinessSettings ToInput() => new()
    {
        ShopName = ShopName, ShopAddress = ShopAddress, ShopPhone = ShopPhone, ShopVatRegistration = ShopVatRegistration, InvoiceFooter = InvoiceFooter,
        VatRatePercent = VatRatePercent, MaxDiscountPercent = MaxDiscountPercent, RegisterVarianceThreshold = RegisterVarianceThreshold,
        ReturnWindowDays = ReturnWindowDays, ReturnAutoApproveLimit = ReturnAutoApproveLimit,
        CancelSameDayOnly = CancelSameDayOnly, BlockPurchaseOrderSelfApproval = BlockPurchaseOrderSelfApproval,
    };

    public static SettingsFormViewModel From(BusinessSettings s) => new()
    {
        ShopName = s.ShopName, ShopAddress = s.ShopAddress, ShopPhone = s.ShopPhone, ShopVatRegistration = s.ShopVatRegistration, InvoiceFooter = s.InvoiceFooter,
        VatRatePercent = s.VatRatePercent, MaxDiscountPercent = s.MaxDiscountPercent, RegisterVarianceThreshold = s.RegisterVarianceThreshold,
        ReturnWindowDays = s.ReturnWindowDays, ReturnAutoApproveLimit = s.ReturnAutoApproveLimit,
        CancelSameDayOnly = s.CancelSameDayOnly, BlockPurchaseOrderSelfApproval = s.BlockPurchaseOrderSelfApproval,
    };
}
