using System.ComponentModel.DataAnnotations;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Domain.People;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GarmentsPOS.Web.Areas.People.ViewModels;

public sealed record EmployeeListViewModel(PagedResult<EmployeeRow> Rows, EmployeeQuery Query, bool CanManage)
{
    public bool IsFiltered => !string.IsNullOrEmpty(Query.Search) || Query.Status is not null;
}

public sealed record EmployeeDetailsViewModel(EmployeeDetails Employee, bool CanManage);

public static class EmployeeLabels
{
    public static (string Text, string Badge) Status(EmploymentStatus status) => status switch
    {
        EmploymentStatus.Active => ("Active", "gp-badge--success"),
        EmploymentStatus.OnLeave => ("On leave", "gp-badge--info"),
        EmploymentStatus.Resigned => ("Resigned", "gp-badge--neutral"),
        EmploymentStatus.Terminated => ("Terminated", "gp-badge--danger"),
        _ => (status.ToString(), "gp-badge--neutral"),
    };
}

public sealed class EmployeeFormViewModel
{
    [BindNever]
    public int? Id { get; set; }

    [StringLength(EmployeeLimits.CodeLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Employee code")]
    public string? Code { get; set; }

    [BindNever]
    public string? SuggestedCode { get; set; }

    [Required(ErrorMessage = "Enter the employee's full name.")]
    [StringLength(EmployeeLimits.NameLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Full name")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the employee's job title.")]
    [StringLength(EmployeeLimits.DesignationLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Job title")]
    public string Designation { get; set; } = string.Empty;

    [StringLength(20, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Phone { get; set; }

    [StringLength(256, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Email { get; set; }

    [StringLength(EmployeeLimits.AddressLength, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Address { get; set; }

    [Required(ErrorMessage = "Enter the date the employee joined.")]
    [Display(Name = "Joining date")]
    public DateOnly? JoiningDate { get; set; }

    [Display(Name = "Employment status")]
    public EmploymentStatus Status { get; set; } = EmploymentStatus.Active;

    [StringLength(30, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "National ID")]
    public string? NationalId { get; set; }

    public bool IsNew => Id is null;

    public EmployeeInput ToInput() => new()
    {
        Code = IsNew ? Code : null,
        FullName = FullName, Designation = Designation, Phone = Phone, Email = Email, Address = Address,
        JoiningDate = JoiningDate, Status = Status, NationalId = NationalId,
    };

    public static EmployeeFormViewModel From(int id, EmployeeInput input) => new()
    {
        Id = id, Code = input.Code, FullName = input.FullName, Designation = input.Designation, Phone = input.Phone, Email = input.Email,
        Address = input.Address, JoiningDate = input.JoiningDate, Status = input.Status, NationalId = input.NationalId,
    };
}
