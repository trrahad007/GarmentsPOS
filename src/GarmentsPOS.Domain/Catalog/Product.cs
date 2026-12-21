using GarmentsPOS.Domain.Common;

namespace GarmentsPOS.Domain.Catalog;

public enum Gender
{
    Men,
    Women,
    Kids,
    Unisex,
}

/// <summary>A style, e.g. "Oxford Shirt" (style code OXF-001). What is sold and stocked are its variants.</summary>
public sealed class Product : AuditableEntity, ISoftDeletable
{
    public required string Name { get; set; }

    /// <summary>Short unique code that starts every variant SKU, e.g. TSH-0012.</summary>
    public required string StyleCode { get; set; }

    public int CategoryId { get; set; }

    public Category? Category { get; set; }

    public int? BrandId { get; set; }

    public Brand? Brand { get; set; }

    public Gender Gender { get; set; }

    public string? Description { get; set; }

    /// <summary>Price given to new variants; each variant keeps its own selling price.</summary>
    public decimal DefaultSellingPrice { get; set; }

    public bool IsActive { get; set; } = true;

    public List<ProductVariant> Variants { get; } = [];

    public List<ProductImage> Images { get; } = [];

    public bool IsDeleted { get; set; }

    public DateTime? DeletedAt { get; set; }

    public string? DeletedById { get; set; }
}

/// <summary>One sellable size × colour of a product, with its own SKU, barcode, price and stock.</summary>
public sealed class ProductVariant : AuditableEntity, ISoftDeletable, IConcurrencyVersioned
{
    public int ProductId { get; set; }

    public Product? Product { get; set; }

    public int SizeId { get; set; }

    public Size? Size { get; set; }

    public int ColorId { get; set; }

    public Color? Color { get; set; }

    public required string Sku { get; set; }

    /// <summary>Supplier barcode (e.g. EAN-13) or an in-store code; optional and unique.</summary>
    public string? Barcode { get; set; }

    public decimal SellingPrice { get; set; }

    /// <summary>Moving weighted-average cost, maintained by goods receiving. Not edited by hand.</summary>
    public decimal AverageCost { get; set; }

    /// <summary>Stock at or below this level triggers a reorder alert.</summary>
    public int ReorderLevel { get; set; }

    public bool IsActive { get; set; } = true;

    public Guid Version { get; set; }

    public bool IsDeleted { get; set; }

    public DateTime? DeletedAt { get; set; }

    public string? DeletedById { get; set; }
}
