using GarmentsPOS.Domain.Catalog;

namespace GarmentsPOS.Application.Features.Catalog;

/// <summary>The catalog lookups managed on the Catalog setup page.</summary>
public enum LookupKind
{
    ItemGroups,
    Categories,
    Brands,
    Sizes,
    Colors,
}

/// <summary>One row of a lookup list. Fields that a kind does not use are null.</summary>
public sealed record LookupRow(
    int Id,
    string Name,
    bool IsActive,
    string? ItemGroupName = null,
    SizeGroup? SizeGroup = null,
    int? SortOrder = null,
    string? HexCode = null,
    string? Description = null,
    int? CategoryCount = null);

/// <summary>Create/edit input for any lookup kind. Each kind validates only the fields it uses.</summary>
public sealed record LookupInput
{
    public string Name { get; init; } = string.Empty;

    public string? Description { get; init; }

    public int SortOrder { get; init; }

    public SizeGroup SizeGroup { get; init; }

    public string? HexCode { get; init; }

    public int? ItemGroupId { get; init; }

    public bool IsActive { get; init; } = true;
}

public sealed record LookupQuery(LookupKind Kind, string? Search = null, bool IncludeInactive = true, int? Page = null, int? PageSize = null);

public sealed record ItemGroupOption(int Id, string Name);
