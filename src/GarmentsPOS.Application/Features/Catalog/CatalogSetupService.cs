using System.Text.RegularExpressions;
using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Domain.Catalog;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Catalog;

/// <summary>
/// Lists and maintains the catalog lookups (item groups, categories, brands, sizes, colours).
/// Names are trimmed and must be unique (case-insensitive) within their scope; removal is a soft delete.
/// Authorization (catalog.view / catalog.manage) is enforced by the calling endpoints.
/// </summary>
public sealed partial class CatalogSetupService(IApplicationDbContext db)
{
    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();

    public async Task<PagedResult<LookupRow>> ListAsync(LookupQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var search = query.Search?.Trim();
        var page = new PageRequest(query.Page, query.PageSize);

        return query.Kind switch
        {
            LookupKind.ItemGroups => await Filter(db.ItemGroups.AsNoTracking(), search, query.IncludeInactive)
                .OrderBy(g => g.SortOrder).ThenBy(g => g.Name)
                .Select(g => new LookupRow(g.Id, g.Name, g.IsActive, null, null, g.SortOrder, null, g.Description, g.Categories.Count(c => !c.IsDeleted)))
                .ToPagedResultAsync(page, cancellationToken).ConfigureAwait(false),
            LookupKind.Categories => await Filter(db.Categories.AsNoTracking(), search, query.IncludeInactive)
                .OrderBy(c => c.ItemGroup!.SortOrder).ThenBy(c => c.ItemGroup!.Name).ThenBy(c => c.Name)
                .Select(c => new LookupRow(c.Id, c.Name, c.IsActive, c.ItemGroup!.Name, c.SizeGroup, null, null, c.Description))
                .ToPagedResultAsync(page, cancellationToken).ConfigureAwait(false),
            LookupKind.Brands => await Filter(db.Brands.AsNoTracking(), search, query.IncludeInactive)
                .OrderBy(b => b.Name)
                .Select(b => new LookupRow(b.Id, b.Name, b.IsActive))
                .ToPagedResultAsync(page, cancellationToken).ConfigureAwait(false),
            LookupKind.Sizes => await Filter(db.Sizes.AsNoTracking(), search, query.IncludeInactive)
                .OrderBy(s => s.SizeGroup).ThenBy(s => s.SortOrder).ThenBy(s => s.Name)
                .Select(s => new LookupRow(s.Id, s.Name, s.IsActive, null, s.SizeGroup, s.SortOrder))
                .ToPagedResultAsync(page, cancellationToken).ConfigureAwait(false),
            LookupKind.Colors => await Filter(db.Colors.AsNoTracking(), search, query.IncludeInactive)
                .OrderBy(c => c.Name)
                .Select(c => new LookupRow(c.Id, c.Name, c.IsActive, null, null, null, c.HexCode))
                .ToPagedResultAsync(page, cancellationToken).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(query), query.Kind, "Unknown lookup kind."),
        };
    }

    /// <summary>The values of one entry for its edit form, or null if it does not exist.</summary>
    public async Task<LookupInput?> GetAsync(LookupKind kind, int id, CancellationToken cancellationToken = default) => kind switch
    {
        LookupKind.ItemGroups => await db.ItemGroups.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new LookupInput { Name = x.Name, Description = x.Description, SortOrder = x.SortOrder, IsActive = x.IsActive })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false),
        LookupKind.Categories => await db.Categories.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new LookupInput { Name = x.Name, Description = x.Description, SizeGroup = x.SizeGroup, ItemGroupId = x.ItemGroupId, IsActive = x.IsActive })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false),
        LookupKind.Brands => await db.Brands.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new LookupInput { Name = x.Name, IsActive = x.IsActive })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false),
        LookupKind.Sizes => await db.Sizes.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new LookupInput { Name = x.Name, SizeGroup = x.SizeGroup, SortOrder = x.SortOrder, IsActive = x.IsActive })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false),
        LookupKind.Colors => await db.Colors.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new LookupInput { Name = x.Name, HexCode = x.HexCode, IsActive = x.IsActive })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown lookup kind."),
    };

    /// <summary>Active item groups, for the category form.</summary>
    public async Task<IReadOnlyList<ItemGroupOption>> ItemGroupOptionsAsync(int? includeId = null, CancellationToken cancellationToken = default) =>
        await db.ItemGroups.AsNoTracking()
            .Where(g => g.IsActive || g.Id == includeId)
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Name)
            .Select(g => new ItemGroupOption(g.Id, g.Name))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>Creates (id null) or updates an entry. Returns the entry's id.</summary>
    public async Task<Result<int>> SaveAsync(LookupKind kind, int? id, LookupInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var name = input.Name?.Trim() ?? string.Empty;
        var description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();

        var invalid = await ValidateAsync(kind, id, input, name, description, cancellationToken).ConfigureAwait(false);
        if (invalid is not null)
        {
            return Result<int>.Fail(invalid);
        }

        CatalogLookup? entity = kind switch
        {
            LookupKind.ItemGroups => id is null ? new ItemGroup { Name = name } : await db.ItemGroups.FindAsync([id.Value], cancellationToken).ConfigureAwait(false),
            LookupKind.Categories => id is null ? new Category { Name = name } : await db.Categories.FindAsync([id.Value], cancellationToken).ConfigureAwait(false),
            LookupKind.Brands => id is null ? new Brand { Name = name } : await db.Brands.FindAsync([id.Value], cancellationToken).ConfigureAwait(false),
            LookupKind.Sizes => id is null ? new Size { Name = name } : await db.Sizes.FindAsync([id.Value], cancellationToken).ConfigureAwait(false),
            LookupKind.Colors => id is null ? new Color { Name = name } : await db.Colors.FindAsync([id.Value], cancellationToken).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown lookup kind."),
        };

        if (entity is null || entity.IsDeleted)
        {
            return Result<int>.Fail(NotFound(kind));
        }

        entity.Name = name;
        entity.IsActive = input.IsActive;
        switch (entity)
        {
            case ItemGroup group:
                group.Description = description;
                group.SortOrder = input.SortOrder;
                break;
            case Category category:
                category.Description = description;
                category.SizeGroup = input.SizeGroup;
                category.ItemGroupId = input.ItemGroupId!.Value;
                break;
            case Size size:
                size.SizeGroup = input.SizeGroup;
                size.SortOrder = input.SortOrder;
                break;
            case Color color:
                color.HexCode = string.IsNullOrWhiteSpace(input.HexCode) ? null : input.HexCode.Trim().ToUpperInvariant();
                break;
        }

        if (id is null)
        {
            AddNew(entity);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(entity.Id);
    }

    /// <summary>Removes an entry (soft delete). Item groups that still have categories cannot be removed.</summary>
    public async Task<Result> DeleteAsync(LookupKind kind, int id, CancellationToken cancellationToken = default)
    {
        CatalogLookup? entity = kind switch
        {
            LookupKind.ItemGroups => await db.ItemGroups.FindAsync([id], cancellationToken).ConfigureAwait(false),
            LookupKind.Categories => await db.Categories.FindAsync([id], cancellationToken).ConfigureAwait(false),
            LookupKind.Brands => await db.Brands.FindAsync([id], cancellationToken).ConfigureAwait(false),
            LookupKind.Sizes => await db.Sizes.FindAsync([id], cancellationToken).ConfigureAwait(false),
            LookupKind.Colors => await db.Colors.FindAsync([id], cancellationToken).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown lookup kind."),
        };

        if (entity is null || entity.IsDeleted)
        {
            return Result.Fail(NotFound(kind));
        }

        if (entity is ItemGroup && await db.Categories.AnyAsync(c => c.ItemGroupId == id, cancellationToken).ConfigureAwait(false))
        {
            return Result.Fail("catalog.group_in_use", $"“{entity.Name}” still has categories. Move or remove its categories first, or deactivate the group instead.");
        }

        if (await InUseByProductsAsync(entity, cancellationToken).ConfigureAwait(false) is { } usedBy)
        {
            return Result.Fail("catalog.in_use", $"\u201c{entity.Name}\u201d is used by {usedBy}. Deactivate it instead, so it stays on those products but isn't offered for new ones.");
        }

        RemoveEntity(entity);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public static string Singular(LookupKind kind) => kind switch
    {
        LookupKind.ItemGroups => "item group",
        LookupKind.Categories => "category",
        LookupKind.Brands => "brand",
        LookupKind.Sizes => "size",
        LookupKind.Colors => "colour",
        _ => "entry",
    };

    private static IQueryable<T> Filter<T>(IQueryable<T> source, string? search, bool includeInactive)
        where T : CatalogLookup
    {
        if (!includeInactive)
        {
            source = source.Where(x => x.IsActive);
        }

        return string.IsNullOrEmpty(search) ? source : source.Where(x => x.Name.Contains(search));
    }

    private async Task<Error?> ValidateAsync(LookupKind kind, int? id, LookupInput input, string name, string? description, CancellationToken cancellationToken)
    {
        var maxName = kind switch
        {
            LookupKind.Sizes => CatalogLimits.SizeNameLength,
            LookupKind.Colors => CatalogLimits.ColorNameLength,
            _ => CatalogLimits.NameLength,
        };

        if (name.Length == 0)
        {
            return new Error("catalog.name_required", "Enter a name.");
        }

        if (name.Length > maxName)
        {
            return new Error("catalog.name_too_long", $"Use {maxName} characters or fewer for the name.");
        }

        if (description is { Length: > CatalogLimits.DescriptionLength })
        {
            return new Error("catalog.description_too_long", $"Use {CatalogLimits.DescriptionLength} characters or fewer for the description.");
        }

        if (input.SortOrder is < 0 or > CatalogLimits.MaxSortOrder)
        {
            return new Error("catalog.sort_order", $"Display order must be between 0 and {CatalogLimits.MaxSortOrder}.");
        }

        if (!Enum.IsDefined(input.SizeGroup))
        {
            return new Error("catalog.size_group", "Choose a size scale.");
        }

        if (kind == LookupKind.Colors && !string.IsNullOrWhiteSpace(input.HexCode) && !HexColor().IsMatch(input.HexCode.Trim()))
        {
            return new Error("catalog.hex", "Enter the swatch colour as # followed by 6 hexadecimal digits, for example #1E3A8A.");
        }

        if (kind == LookupKind.Categories)
        {
            if (input.ItemGroupId is not { } groupId || !await db.ItemGroups.AnyAsync(g => g.Id == groupId, cancellationToken).ConfigureAwait(false))
            {
                return new Error("catalog.group_required", "Choose the item group this category belongs to.");
            }
        }

        var lowered = name.ToLower(System.Globalization.CultureInfo.InvariantCulture);
        var duplicate = kind switch
        {
            LookupKind.ItemGroups => await db.ItemGroups.AnyAsync(x => x.Id != id && x.Name.ToLower() == lowered, cancellationToken).ConfigureAwait(false),
            LookupKind.Categories => await db.Categories.AnyAsync(x => x.Id != id && x.ItemGroupId == input.ItemGroupId && x.Name.ToLower() == lowered, cancellationToken).ConfigureAwait(false),
            LookupKind.Brands => await db.Brands.AnyAsync(x => x.Id != id && x.Name.ToLower() == lowered, cancellationToken).ConfigureAwait(false),
            LookupKind.Sizes => await db.Sizes.AnyAsync(x => x.Id != id && x.SizeGroup == input.SizeGroup && x.Name.ToLower() == lowered, cancellationToken).ConfigureAwait(false),
            LookupKind.Colors => await db.Colors.AnyAsync(x => x.Id != id && x.Name.ToLower() == lowered, cancellationToken).ConfigureAwait(false),
            _ => false,
        };

        return duplicate
            ? new Error("catalog.duplicate", kind switch
            {
                LookupKind.Categories => $"This item group already has a category called “{name}”.",
                LookupKind.Sizes => $"This size scale already has a size called “{name}”.",
                _ => $"A{(Singular(kind)[0] is 'i' ? "n" : string.Empty)} {Singular(kind)} called “{name}” already exists.",
            })
            : null;
    }

    /// <summary>A description of what still uses the entry ("3 products"), or null when nothing does.</summary>
    private async Task<string?> InUseByProductsAsync(CatalogLookup entity, CancellationToken cancellationToken)
    {
        var count = entity switch
        {
            Category c => await db.Products.CountAsync(p => p.CategoryId == c.Id, cancellationToken).ConfigureAwait(false),
            Brand b => await db.Products.CountAsync(p => p.BrandId == b.Id, cancellationToken).ConfigureAwait(false),
            Size s => await db.ProductVariants.CountAsync(v => v.SizeId == s.Id, cancellationToken).ConfigureAwait(false),
            Color c => await db.ProductVariants.CountAsync(v => v.ColorId == c.Id, cancellationToken).ConfigureAwait(false),
            _ => 0,
        };

        var noun = entity is Size or Color ? "product variant" : "product";
        return count == 0 ? null : $"{count} {noun}{(count == 1 ? string.Empty : "s")}";
    }

    private void AddNew(CatalogLookup entity)
    {
        switch (entity)
        {
            case ItemGroup x: db.ItemGroups.Add(x); break;
            case Category x: db.Categories.Add(x); break;
            case Brand x: db.Brands.Add(x); break;
            case Size x: db.Sizes.Add(x); break;
            case Color x: db.Colors.Add(x); break;
        }
    }

    private void RemoveEntity(CatalogLookup entity)
    {
        switch (entity)
        {
            case ItemGroup x: db.ItemGroups.Remove(x); break;
            case Category x: db.Categories.Remove(x); break;
            case Brand x: db.Brands.Remove(x); break;
            case Size x: db.Sizes.Remove(x); break;
            case Color x: db.Colors.Remove(x); break;
        }
    }

    private static Error NotFound(LookupKind kind) =>
        new("catalog.not_found", $"That {Singular(kind)} no longer exists. It may have been removed by someone else.");
}
