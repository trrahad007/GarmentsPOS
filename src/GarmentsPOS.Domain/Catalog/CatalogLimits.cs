namespace GarmentsPOS.Domain.Catalog;

/// <summary>Column lengths shared by the database mapping and input validation.</summary>
public static class CatalogLimits
{
    public const int NameLength = 100;
    public const int SizeNameLength = 20;
    public const int ColorNameLength = 50;
    public const int DescriptionLength = 500;
    public const int MaxSortOrder = 9999;
}
