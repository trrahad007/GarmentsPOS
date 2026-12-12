using System.ComponentModel.DataAnnotations;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Domain.Catalog;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace GarmentsPOS.Web.Areas.Catalog.ViewModels;

/// <summary>URL slugs and display names for the lookup kinds.</summary>
public static class LookupKinds
{
    private static readonly (LookupKind Kind, string Slug, string Title)[] All =
    [
        (LookupKind.ItemGroups, "item-groups", "Item groups"),
        (LookupKind.Categories, "categories", "Categories"),
        (LookupKind.Brands, "brands", "Brands"),
        (LookupKind.Sizes, "sizes", "Sizes"),
        (LookupKind.Colors, "colours", "Colours"),
    ];

    public static IEnumerable<(LookupKind Kind, string Slug, string Title)> Tabs => All;

    public static bool TryParse(string? slug, out LookupKind kind)
    {
        var match = All.FirstOrDefault(k => string.Equals(k.Slug, slug, StringComparison.OrdinalIgnoreCase));
        kind = match.Kind;
        return match.Slug is not null;
    }

    public static string Slug(LookupKind kind) => All.Single(k => k.Kind == kind).Slug;

    public static string Title(LookupKind kind) => All.Single(k => k.Kind == kind).Title;

    public static string SizeGroupName(SizeGroup group) => group switch
    {
        SizeGroup.Alpha => "Letter sizes (S, M, L)",
        SizeGroup.Waist => "Waist (inches)",
        SizeGroup.Kids => "Kids (age)",
        SizeGroup.Free => "Free size",
        _ => group.ToString(),
    };

    public static IEnumerable<SelectListItem> SizeGroupOptions(SizeGroup selected) =>
        Enum.GetValues<SizeGroup>().Select(g => new SelectListItem(SizeGroupName(g), g.ToString(), g == selected));
}

public sealed record LookupListViewModel(LookupKind Kind, PagedResult<LookupRow> Rows, string? Search, bool CanManage);

public sealed class LookupFormViewModel
{
    /// <summary>Set by the controller from the route; never bound from the request.</summary>
    [BindNever]
    public LookupKind Kind { get; set; }

    /// <summary>Set by the controller from the route; never bound from the request.</summary>
    [BindNever]
    public int? Id { get; set; }

    [Required(ErrorMessage = "Enter a name.")]
    [StringLength(CatalogLimits.NameLength, ErrorMessage = "Use {1} characters or fewer.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(CatalogLimits.DescriptionLength, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Description { get; set; }

    [Range(0, CatalogLimits.MaxSortOrder, ErrorMessage = "Use a number from {1} to {2}.")]
    [Display(Name = "Display order")]
    public int SortOrder { get; set; }

    [Display(Name = "Size scale")]
    public SizeGroup SizeGroup { get; set; }

    [Display(Name = "Swatch colour")]
    [RegularExpression("^#[0-9A-Fa-f]{6}$", ErrorMessage = "Use # followed by 6 hexadecimal digits, for example #1E3A8A.")]
    public string? HexCode { get; set; }

    [Display(Name = "Item group")]
    public int? ItemGroupId { get; set; }

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    public IReadOnlyList<ItemGroupOption> ItemGroups { get; set; } = [];

    public bool IsNew => Id is null;

    public LookupInput ToInput() => new()
    {
        Name = Name,
        Description = Description,
        SortOrder = SortOrder,
        SizeGroup = SizeGroup,
        HexCode = HexCode,
        ItemGroupId = ItemGroupId,
        IsActive = IsActive,
    };

    public static LookupFormViewModel From(LookupKind kind, int? id, LookupInput input) => new()
    {
        Kind = kind,
        Id = id,
        Name = input.Name,
        Description = input.Description,
        SortOrder = input.SortOrder,
        SizeGroup = input.SizeGroup,
        HexCode = input.HexCode,
        ItemGroupId = input.ItemGroupId,
        IsActive = input.IsActive,
    };
}
