using System.ComponentModel.DataAnnotations;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.People;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GarmentsPOS.Web.Areas.People.ViewModels;

public sealed record SupplierListViewModel(PagedResult<SupplierRow> Rows, SupplierQuery Query, bool CanManage, IReadOnlyDictionary<int, decimal> Payables, bool SeesBalances)
{
    public bool IsFiltered => !string.IsNullOrEmpty(Query.Search) || Query.Status != ActiveFilter.All || Query.Owed;

    public decimal PayableTo(int supplierId) => Payables.GetValueOrDefault(supplierId);
}

public sealed record SupplierDetailsViewModel(
    SupplierDetails Supplier, bool CanManage, SupplierAccount? Account = null, bool CanPay = false, int? PaidPaymentId = null)
{
    /// <summary>The payment just made, when it belongs to this supplier (offers its voucher).</summary>
    public MadePayment? JustPaid => PaidPaymentId is { } id ? Account?.RecentPayments.FirstOrDefault(p => p.PaymentId == id) : null;
}

/// <summary>The supplier payment form. The amounts per receipt are worked out on the server.</summary>
public sealed class PaySupplierInput
{
    public int? PaymentMethodId { get; set; }

    public decimal? Amount { get; set; }

    public string? Reference { get; set; }

    public string? Notes { get; set; }

    public int? GoodsReceiptId { get; set; }
}

public sealed record PaySupplierViewModel(
    SupplierAccount Account,
    IReadOnlyList<GarmentsPOS.Application.Features.Sales.PosPaymentMethod> Methods,
    PaySupplierInput Input,
    IReadOnlyList<string> Errors,
    bool HasOpenRegister)
{
    public OpenReceipt? ChosenReceipt => Input.GoodsReceiptId is { } id ? Account.OpenReceipts.FirstOrDefault(r => r.GoodsReceiptId == id) : null;

    public decimal SuggestedAmount => Input.Amount ?? ChosenReceipt?.Outstanding ?? Account.TotalPayable;
}

public sealed record SupplierVoucherViewModel(SupplierPaymentVoucher Voucher, int SupplierId, bool AutoPrint);

public sealed class SupplierFormViewModel
{
    [BindNever]
    public int? Id { get; set; }

    [StringLength(SupplierLimits.CodeLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Supplier code")]
    public string? Code { get; set; }

    [BindNever]
    public string? SuggestedCode { get; set; }

    [Required(ErrorMessage = "Enter the supplier's name.")]
    [StringLength(SupplierLimits.NameLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Supplier name")]
    public string Name { get; set; } = string.Empty;

    [StringLength(SupplierLimits.NameLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Registered company name")]
    public string? CompanyName { get; set; }

    [StringLength(SupplierLimits.ContactLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Contact person")]
    public string? ContactPerson { get; set; }

    [StringLength(SupplierLimits.PhoneLength, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Phone { get; set; }

    [StringLength(SupplierLimits.EmailLength, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Email { get; set; }

    [StringLength(SupplierLimits.AddressLength, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Address { get; set; }

    [Range(0, SupplierLimits.MaxPaymentTermsDays, ErrorMessage = "Use a number of days from {1} to {2}.")]
    [Display(Name = "Payment terms (days)")]
    public int PaymentTermsDays { get; set; } = 30;

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    public bool IsNew => Id is null;

    public SupplierInput ToInput() => new()
    {
        Code = IsNew ? Code : null,
        Name = Name, CompanyName = CompanyName, ContactPerson = ContactPerson, Phone = Phone, Email = Email,
        Address = Address, PaymentTermsDays = PaymentTermsDays, IsActive = IsActive,
    };

    public static SupplierFormViewModel From(int id, SupplierInput input) => new()
    {
        Id = id, Code = input.Code, Name = input.Name, CompanyName = input.CompanyName, ContactPerson = input.ContactPerson,
        Phone = input.Phone, Email = input.Email, Address = input.Address, PaymentTermsDays = input.PaymentTermsDays, IsActive = input.IsActive,
    };
}

public static class SupplierLabels
{
    public static string Terms(int days) => days == 0 ? "On delivery" : days == 1 ? "1 day" : $"{days} days";
}
