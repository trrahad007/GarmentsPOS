using GarmentsPOS.Domain.Catalog;

namespace GarmentsPOS.Application.Features.Catalog;

public enum ProductStatusFilter
{
    All,
    Active,
    Inactive,
}

public sealed record ProductQuery(string? Search = null, int? CategoryId = null, ProductStatusFilter Status = ProductStatusFilter.All, int? Page = null, int? PageSize = null);

public sealed record ProductRow(
    int Id,
    string Name,
    string StyleCode,
    string CategoryName,
    string ItemGroupName,
    string? BrandName,
    int VariantCount,
    decimal? MinPrice,
    decimal? MaxPrice,
    decimal DefaultSellingPrice,
    bool IsActive,
    int? ImageId = null);

public sealed record ProductInput
{
    public string Name { get; init; } = string.Empty;

    public string StyleCode { get; init; } = string.Empty;

    public int? CategoryId { get; init; }

    public int? BrandId { get; init; }

    public Gender Gender { get; init; } = Gender.Unisex;

    public string? Description { get; init; }

    public decimal DefaultSellingPrice { get; init; }

    public bool IsActive { get; init; } = true;
}

public sealed record CategoryOption(int Id, string Name, string ItemGroupName, SizeGroup SizeGroup);

public sealed record BrandOption(int Id, string Name);

public sealed record ProductFormOptions(IReadOnlyList<CategoryOption> Categories, IReadOnlyList<BrandOption> Brands);

public sealed record VariantRow(
    int Id,
    int SizeId,
    string SizeName,
    int ColorId,
    string ColorName,
    string? ColorHex,
    string Sku,
    string? Barcode,
    decimal SellingPrice,
    decimal AverageCost,
    int ReorderLevel,
    bool IsActive);

public sealed record OptionChoice(int Id, string Name, string? Hex = null);

public sealed record ProductDetails(
    int Id,
    string Name,
    string StyleCode,
    string CategoryName,
    string ItemGroupName,
    SizeGroup SizeGroup,
    string? BrandName,
    Gender Gender,
    string? Description,
    decimal DefaultSellingPrice,
    bool IsActive,
    IReadOnlyList<VariantRow> Variants,
    IReadOnlyList<OptionChoice> AvailableSizes,
    IReadOnlyList<OptionChoice> AvailableColors);

public sealed record GenerateVariantsInput
{
    public IReadOnlyList<int> SizeIds { get; init; } = [];

    public IReadOnlyList<int> ColorIds { get; init; } = [];

    /// <summary>Price for the new variants; null uses the product's default price.</summary>
    public decimal? SellingPrice { get; init; }

    public int ReorderLevel { get; init; }
}

public sealed record VariantInput
{
    public decimal SellingPrice { get; init; }

    public string? Barcode { get; init; }

    public int ReorderLevel { get; init; }

    public bool IsActive { get; init; } = true;

    /// <summary>The version the user edited; a newer version in the database means someone else changed it.</summary>
    public Guid Version { get; init; }
}

public sealed record VariantEditView(int ProductId, string ProductName, string StyleCode, int VariantId, string Sku, string SizeName, string ColorName, decimal AverageCost, VariantInput Input);
