using System.ComponentModel.DataAnnotations;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Accounts;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Security;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GarmentsPOS.Web.Areas.Admin.ViewModels;

public sealed record UserListViewModel(PagedResult<UserRow> Rows, UserQuery Query)
{
    public bool IsFiltered => !string.IsNullOrEmpty(Query.Search) || !string.IsNullOrEmpty(Query.Role) || Query.Status != ActiveFilter.All;
}

public sealed record UserDetailsViewModel(UserDetails User, IReadOnlyList<string> Errors);

public static class RoleLabels
{
    public static string Of(string? role) => role switch
    {
        Roles.Admin => "Administrator",
        Roles.Manager => "Manager",
        Roles.SalesEmployee => "Sales employee",
        Roles.InventoryOfficer => "Inventory officer",
        Roles.Supplier => "Supplier portal",
        null => "No role",
        _ => role,
    };
}

public sealed class UserFormViewModel
{
    [BindNever]
    public string? Id { get; set; }

    [BindNever]
    public UserFormOptions Options { get; set; } = new([], []);

    [StringLength(UserLimits.UserNameMaxLength, MinimumLength = UserLimits.UserNameMinLength, ErrorMessage = "Use {2} to {1} characters.")]
    [Display(Name = "User name")]
    public string? UserName { get; set; }

    [Required(ErrorMessage = "Enter the person's full name.")]
    [StringLength(UserLimits.FullNameLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Full name")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter an email address.")]
    [StringLength(UserLimits.EmailLength, ErrorMessage = "Use {1} characters or fewer.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Choose a role.")]
    public string Role { get; set; } = Roles.SalesEmployee;

    [Display(Name = "Employee")]
    public int? EmployeeId { get; set; }

    [Display(Name = "Supplier")]
    public int? SupplierId { get; set; }

    [DataType(DataType.Password)]
    [Display(Name = "Temporary password")]
    public string? TemporaryPassword { get; set; }

    public string? ConcurrencyStamp { get; set; }

    public bool IsNew => Id is null;

    public NewUserInput ToNewInput() => new()
    {
        UserName = UserName ?? string.Empty, FullName = FullName, Email = Email, Role = Role,
        EmployeeId = Role == Roles.Supplier ? null : EmployeeId, SupplierId = Role == Roles.Supplier ? SupplierId : null,
        TemporaryPassword = TemporaryPassword ?? string.Empty,
    };

    public EditUserInput ToEditInput() => new()
    {
        FullName = FullName, Email = Email, Role = Role,
        EmployeeId = Role == Roles.Supplier ? null : EmployeeId, SupplierId = Role == Roles.Supplier ? SupplierId : null,
        ConcurrencyStamp = ConcurrencyStamp ?? string.Empty,
    };

    public static UserFormViewModel From(UserDetails user) => new()
    {
        Id = user.Id, UserName = user.UserName, FullName = user.FullName, Email = user.Email ?? string.Empty, Role = user.Role ?? Roles.SalesEmployee,
        EmployeeId = user.EmployeeId, SupplierId = user.SupplierId, ConcurrencyStamp = user.ConcurrencyStamp,
    };
}
