using System.ComponentModel.DataAnnotations;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Validation;
using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.People;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GarmentsPOS.Web.Areas.People.ViewModels;

public sealed record CustomerListViewModel(PagedResult<CustomerRow> Rows, CustomerQuery Query, bool CanManage, IReadOnlyDictionary<int, decimal> Dues)
{
    public bool IsFiltered => !string.IsNullOrEmpty(Query.Search) || Query.Status != ActiveFilter.All || Query.WithDue;

    public decimal DueOf(int customerId) => Dues.GetValueOrDefault(customerId);
}

public sealed record CustomerDetailsViewModel(
    CustomerDetails Customer, bool CanManage, CustomerAccount? Account = null, bool CanCollect = false, int? ReceivedPaymentId = null)
{
    /// <summary>The payment just collected, when it belongs to this customer (offers its receipt).</summary>
    public ReceivedPayment? JustReceived => ReceivedPaymentId is { } id ? Account?.RecentPayments.FirstOrDefault(p => p.PaymentId == id) : null;
}

public sealed class CustomerFormViewModel
{
    [BindNever]
    public int? Id { get; set; }

    [StringLength(CustomerLimits.CodeLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Customer code")]
    public string? Code { get; set; }

    [BindNever]
    public string? SuggestedCode { get; set; }

    [Required(ErrorMessage = "Enter the customer's name.")]
    [StringLength(CustomerLimits.NameLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Full name")]
    public string Name { get; set; } = string.Empty;

    [StringLength(ContactFormat.PhoneLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Mobile number")]
    public string? Phone { get; set; }

    [StringLength(ContactFormat.EmailLength, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Email { get; set; }

    [StringLength(CustomerLimits.AddressLength, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Address { get; set; }

    [Display(Name = "Credit limit (৳)")]
    public decimal CreditLimit { get; set; }

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    /// <summary>Whether this user may change the credit limit (otherwise the field is read-only).</summary>
    [BindNever]
    public bool CanEditCreditLimit { get; set; }

    public bool IsNew => Id is null;

    public CustomerInput ToInput() => new()
    {
        Code = IsNew ? Code : null,
        Name = Name, Phone = Phone, Email = Email, Address = Address, CreditLimit = CreditLimit, IsActive = IsActive,
    };

    public static CustomerFormViewModel From(int id, CustomerInput input) => new()
    {
        Id = id, Code = input.Code, Name = input.Name, Phone = input.Phone, Email = input.Email, Address = input.Address,
        CreditLimit = input.CreditLimit, IsActive = input.IsActive,
    };
}

public static class CustomerLabels
{
    public static string Credit(decimal limit) => limit == 0m ? "Cash only" : Formatting.Money.Format(limit);
}

/// <summary>The due collection form. Only the method, amount, reference and notes come from the user.</summary>
public sealed class CollectDueInput
{
    public int? PaymentMethodId { get; set; }

    public decimal? Amount { get; set; }

    public string? Reference { get; set; }

    public string? Notes { get; set; }

    /// <summary>Set when collecting for one invoice (from the invoice page); otherwise the oldest invoices are settled first.</summary>
    public int? SaleId { get; set; }
}

public sealed record CollectDueViewModel(
    CustomerAccount Account,
    IReadOnlyList<GarmentsPOS.Application.Features.Sales.PosPaymentMethod> Methods,
    CollectDueInput Input,
    IReadOnlyList<string> Errors)
{
    public OpenInvoice? ChosenInvoice => Input.SaleId is { } id ? Account.OpenInvoices.FirstOrDefault(i => i.SaleId == id) : null;

    /// <summary>The amount the form suggests: everything due (on the chosen invoice, or in total).</summary>
    public decimal SuggestedAmount => Input.Amount ?? ChosenInvoice?.DueAmount ?? Account.TotalDue;
}

public sealed record DueReceiptViewModel(DueReceipt Receipt, int CustomerId, bool AutoPrint);

/// <summary>A customer added from the POS: name and mobile number.</summary>
public sealed class QuickCustomerDto
{
    public string? Name { get; set; }

    public string? Phone { get; set; }
}
