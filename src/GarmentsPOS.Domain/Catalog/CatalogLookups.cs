using GarmentsPOS.Domain.Common;

namespace GarmentsPOS.Domain.Catalog;

/// <summary>Common shape of the catalog lookups: soft-deletable, can be switched off for new products.</summary>
public abstract class CatalogLookup : AuditableEntity, ISoftDeletable
{
    public required string Name { get; set; }

    /// <summary>Inactive entries stay on existing products but are not offered for new ones.</summary>
    public bool IsActive { get; set; } = true;

    public bool IsDeleted { get; set; }

    public DateTime? DeletedAt { get; set; }

    public string? DeletedById { get; set; }
}

/// <summary>Top-level grouping such as Menswear or Accessories.</summary>
public sealed class ItemGroup : CatalogLookup
{
    public string? Description { get; set; }

    public int SortOrder { get; set; }

    public List<Category> Categories { get; } = [];
}

/// <summary>A product category inside an item group, e.g. Menswear › Shirts.</summary>
public sealed class Category : CatalogLookup
{
    public int ItemGroupId { get; set; }

    public ItemGroup? ItemGroup { get; set; }

    /// <summary>The size scale offered for products in this category.</summary>
    public SizeGroup SizeGroup { get; set; }

    public string? Description { get; set; }
}

public sealed class Brand : CatalogLookup
{
}

/// <summary>A size within a size scale, e.g. M (Alpha) or 32 (Waist).</summary>
public sealed class Size : CatalogLookup
{
    public SizeGroup SizeGroup { get; set; }

    /// <summary>Display order within the scale (S before M before L).</summary>
    public int SortOrder { get; set; }
}

public sealed class Color : CatalogLookup
{
    /// <summary>Optional swatch colour, <c>#RRGGBB</c>.</summary>
    public string? HexCode { get; set; }
}
