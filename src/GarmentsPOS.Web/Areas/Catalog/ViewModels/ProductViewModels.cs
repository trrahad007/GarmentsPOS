using System.ComponentModel.DataAnnotations;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Domain.Catalog;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace GarmentsPOS.Web.Areas.Catalog.ViewModels;

public static class ProductLabels
{
    public static string GenderName(Gender gender) => gender switch
    {
        Gender.Men => "Men",
        Gender.Women => "Women",
        Gender.Kids => "Kids",
        Gender.Unisex => "Unisex",
        _ => gender.ToString(),
    };

    public static IEnumerable<SelectListItem> GenderOptions(Gender selected) =>
        Enum.GetValues<Gender>().Select(g => new SelectListItem(GenderName(g), g.ToString(), g == selected));
}

public sealed record ProductListViewModel(
    PagedResult<ProductRow> Rows,
    string? Search,
    int? CategoryId,
    ProductStatusFilter Status,
    IReadOnlyList<CategoryOption> Categories,
    bool CanManage)
{
    public bool IsFiltered => !string.IsNullOrEmpty(Search) || CategoryId is not null || Status != ProductStatusFilter.All;
}

public sealed class ProductFormViewModel
{
    /// <summary>Set by the controller from the route; never bound from the request.</summary>
    [BindNever]
    public int? Id { get; set; }

    [Required(ErrorMessage = "Enter the product name.")]
    [StringLength(150, ErrorMessage = "Use {1} characters or fewer.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter a style code.")]
    [StringLength(ProductCodes.StyleCodeLength, ErrorMessage = "Use {1} characters or fewer.")]
    [Display(Name = "Style code")]
    public string StyleCode { get; set; } = string.Empty;

    [Required(ErrorMessage = "Choose a category.")]
    [Display(Name = "Category")]
    public int? CategoryId { get; set; }

    [Display(Name = "Brand")]
    public int? BrandId { get; set; }

    [Display(Name = "For")]
    public Gender Gender { get; set; } = Gender.Unisex;

    [StringLength(1000, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Description { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ErrorMessage = "Enter a price between 0 and 9,999,999.99.")]
    [Display(Name = "Default selling price (৳)")]
    public decimal DefaultSellingPrice { get; set; }

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    [BindNever]
    public ProductFormOptions Options { get; set; } = new([], []);

    [BindNever]
    public bool CanEditPrice { get; set; }

    [BindNever]
    public bool HasVariants { get; set; }

    public bool IsNew => Id is null;

    public ProductInput ToInput() => new()
    {
        Name = Name,
        StyleCode = StyleCode,
        CategoryId = CategoryId,
        BrandId = BrandId,
        Gender = Gender,
        Description = Description,
        DefaultSellingPrice = DefaultSellingPrice,
        IsActive = IsActive,
    };

    public static ProductFormViewModel From(int id, ProductInput input) => new()
    {
        Id = id,
        Name = input.Name,
        StyleCode = input.StyleCode,
        CategoryId = input.CategoryId,
        BrandId = input.BrandId,
        Gender = input.Gender,
        Description = input.Description,
        DefaultSellingPrice = input.DefaultSellingPrice,
        IsActive = input.IsActive,
    };
}

public sealed class GenerateVariantsViewModel
{
    public List<int> SizeIds { get; set; } = [];

    public List<int> ColorIds { get; set; } = [];

    [Range(typeof(decimal), "0", "9999999.99", ErrorMessage = "Enter a price between 0 and 9,999,999.99.")]
    public decimal? SellingPrice { get; set; }

    [Range(0, ProductService.MaxReorderLevel, ErrorMessage = "Use a number from {1} to {2}.")]
    public int ReorderLevel { get; set; }

    public GenerateVariantsInput ToInput() => new() { SizeIds = SizeIds, ColorIds = ColorIds, SellingPrice = SellingPrice, ReorderLevel = ReorderLevel };
}

public sealed record ProductDetailsViewModel(
    ProductDetails Product,
    bool CanManage,
    bool CanManageVariants,
    bool CanEditPrices,
    GenerateVariantsViewModel Generate,
    IReadOnlyList<ProductImageView> Images);

public sealed class VariantFormViewModel
{
    [BindNever]
    public VariantEditView? View { get; set; }

    [BindNever]
    public bool CanEditPrice { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ErrorMessage = "Enter a price between 0 and 9,999,999.99.")]
    [Display(Name = "Selling price (৳)")]
    public decimal SellingPrice { get; set; }

    [StringLength(ProductCodes.BarcodeLength, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Barcode { get; set; }

    [Range(0, ProductService.MaxReorderLevel, ErrorMessage = "Use a number from {1} to {2}.")]
    [Display(Name = "Reorder level")]
    public int ReorderLevel { get; set; }

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    public Guid Version { get; set; }

    public VariantInput ToInput() => new() { SellingPrice = SellingPrice, Barcode = Barcode, ReorderLevel = ReorderLevel, IsActive = IsActive, Version = Version };

    public static VariantFormViewModel From(VariantEditView view) => new()
    {
        View = view,
        SellingPrice = view.Input.SellingPrice,
        Barcode = view.Input.Barcode,
        ReorderLevel = view.Input.ReorderLevel,
        IsActive = view.Input.IsActive,
        Version = view.Input.Version,
    };
}

/// <summary>The photo upload form on the product page.</summary>
public sealed class ProductImageFormViewModel
{
    public IFormFile? File { get; set; }

    public int? ColorId { get; set; }
}
