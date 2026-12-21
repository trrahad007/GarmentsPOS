using GarmentsPOS.Domain.Common;

namespace GarmentsPOS.Domain.Catalog;

/// <summary>
/// A photo of a product, optionally of one colour. The file itself lives in file storage under <see cref="FilePath"/>;
/// the primary image is the one shown on the product list and the POS. Images are not business records: removing one
/// deletes the row and its file.
/// </summary>
public sealed class ProductImage : AuditableEntity
{
    public const int FilePathLength = 100;

    public int ProductId { get; set; }

    public Product? Product { get; set; }

    /// <summary>The colour the photo shows, when it shows one colour of a multi-colour style.</summary>
    public int? ColorId { get; set; }

    public Color? Color { get; set; }

    /// <summary>Storage key, e.g. <c>products/3f2a….jpg</c>. Chosen by the server, never by the uploader.</summary>
    public required string FilePath { get; set; }

    public bool IsPrimary { get; set; }

    public int SortOrder { get; set; }
}
