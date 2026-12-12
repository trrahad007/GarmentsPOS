namespace GarmentsPOS.Domain.Catalog;

/// <summary>Which size scale a size belongs to; a category says which scale its products use.</summary>
public enum SizeGroup
{
    /// <summary>XS, S, M, L, XL …</summary>
    Alpha,

    /// <summary>Trouser waist in inches: 28, 30, 32 …</summary>
    Waist,

    /// <summary>Children's ages: 2Y, 4Y …</summary>
    Kids,

    /// <summary>One size fits all.</summary>
    Free,
}
