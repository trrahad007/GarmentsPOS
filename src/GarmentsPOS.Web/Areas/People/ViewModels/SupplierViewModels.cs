using System.ComponentModel.DataAnnotations;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.People;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GarmentsPOS.Web.Areas.People.ViewModels;

public sealed record SupplierListViewModel(PagedResult<SupplierRow> Rows, SupplierQuery Query, bool CanManage)
{
    public bool IsFiltered => !string.IsNullOrEmpty(Query.Search) || Query.Status != ActiveFilter.All;
}

public sealed record SupplierDetailsViewModel(SupplierDetails Supplier, bool CanManage);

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
