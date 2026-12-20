using System.ComponentModel.DataAnnotations;
using GarmentsPOS.Application.Features.Administration;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GarmentsPOS.Web.Areas.Administration.ViewModels;

public sealed record TillSetupViewModel(IReadOnlyList<PaymentMethodRow> Methods, IReadOnlyList<RegisterRow> Registers);

public sealed class PaymentMethodFormViewModel
{
    [BindNever]
    public int? Id { get; set; }

    [BindNever]
    public bool IsCash { get; set; }

    [StringLength(20, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Code { get; set; }

    [Required(ErrorMessage = "Enter a name.")]
    [StringLength(50, ErrorMessage = "Use {1} characters or fewer.")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "Needs a reference (transaction ID or card slip number)")]
    public bool RequiresReference { get; set; }

    [Display(Name = "Offered at the till")]
    public bool IsActive { get; set; } = true;

    [Range(0, 999, ErrorMessage = "Use {1} to {2}.")]
    [Display(Name = "Position in the list")]
    public int SortOrder { get; set; } = 50;

    public bool IsNew => Id is null;

    public PaymentMethodInput ToInput() => new() { Code = IsNew ? Code : null, Name = Name, RequiresReference = RequiresReference, IsActive = IsActive, SortOrder = SortOrder };

    public static PaymentMethodFormViewModel From(PaymentMethodRow m) => new()
    {
        Id = m.Id, IsCash = m.IsCash, Code = m.Code, Name = m.Name, RequiresReference = m.RequiresReference, IsActive = m.IsActive, SortOrder = m.SortOrder,
    };
}

public sealed class RegisterFormViewModel
{
    [BindNever]
    public int? Id { get; set; }

    [BindNever]
    public IReadOnlyList<WarehouseOption> Warehouses { get; set; } = [];

    [Required(ErrorMessage = "Enter a name.")]
    [StringLength(50, ErrorMessage = "Use {1} characters or fewer.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Choose a warehouse.")]
    [Display(Name = "Sells from")]
    public int? WarehouseId { get; set; }

    [Display(Name = "In use")]
    public bool IsActive { get; set; } = true;

    public bool IsNew => Id is null;

    public RegisterInput ToInput() => new() { Name = Name, WarehouseId = WarehouseId, IsActive = IsActive };

    public static RegisterFormViewModel From(RegisterRow r) => new() { Id = r.Id, Name = r.Name, WarehouseId = r.WarehouseId, IsActive = r.IsActive };
}
