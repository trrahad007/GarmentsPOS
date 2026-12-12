using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.UnitTests.Catalog;

public sealed class CatalogSetupServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private CatalogSetupService Catalog => _host.Catalog;

    [Fact]
    public async Task Names_are_trimmed_and_saved()
    {
        var result = await Catalog.SaveAsync(LookupKind.Brands, null, new LookupInput { Name = "  Nodi Wear  " }, _ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("Nodi Wear", (await _host.Db.Brands.SingleAsync(_ct)).Name);
    }

    [Theory]
    [InlineData("nodi wear")]
    [InlineData("NODI WEAR ")]
    public async Task Duplicate_names_are_refused_regardless_of_case(string duplicate)
    {
        await Catalog.SaveAsync(LookupKind.Brands, null, new LookupInput { Name = "Nodi Wear" }, _ct);

        var result = await Catalog.SaveAsync(LookupKind.Brands, null, new LookupInput { Name = duplicate }, _ct);

        Assert.Equal("catalog.duplicate", Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task Renaming_an_entry_to_its_own_name_is_allowed()
    {
        var id = (await Catalog.SaveAsync(LookupKind.Brands, null, new LookupInput { Name = "Urban Thread" }, _ct)).Value;

        var result = await Catalog.SaveAsync(LookupKind.Brands, id, new LookupInput { Name = "urban thread", IsActive = false }, _ct);

        Assert.True(result.IsSuccess);
        var brand = await _host.Db.Brands.AsNoTracking().SingleAsync(_ct);
        Assert.Equal("urban thread", brand.Name);
        Assert.False(brand.IsActive);
    }

    [Fact]
    public async Task The_same_category_name_is_allowed_in_different_groups_but_not_twice_in_one()
    {
        var men = (await Catalog.SaveAsync(LookupKind.ItemGroups, null, new LookupInput { Name = "Men" }, _ct)).Value;
        var kids = (await Catalog.SaveAsync(LookupKind.ItemGroups, null, new LookupInput { Name = "Kids" }, _ct)).Value;

        Assert.True((await Catalog.SaveAsync(LookupKind.Categories, null, new LookupInput { Name = "Shirts", ItemGroupId = men }, _ct)).IsSuccess);
        Assert.True((await Catalog.SaveAsync(LookupKind.Categories, null, new LookupInput { Name = "Shirts", ItemGroupId = kids, SizeGroup = SizeGroup.Kids }, _ct)).IsSuccess);
        var again = await Catalog.SaveAsync(LookupKind.Categories, null, new LookupInput { Name = "shirts", ItemGroupId = men }, _ct);

        Assert.Contains("already has a category", Assert.Single(again.Errors).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_category_needs_an_existing_item_group()
    {
        var missing = await Catalog.SaveAsync(LookupKind.Categories, null, new LookupInput { Name = "Shirts" }, _ct);
        var unknown = await Catalog.SaveAsync(LookupKind.Categories, null, new LookupInput { Name = "Shirts", ItemGroupId = 999 }, _ct);

        Assert.Equal("catalog.group_required", Assert.Single(missing.Errors).Code);
        Assert.Equal("catalog.group_required", Assert.Single(unknown.Errors).Code);
    }

    [Fact]
    public async Task Size_names_are_unique_within_their_scale_only()
    {
        Assert.True((await Catalog.SaveAsync(LookupKind.Sizes, null, new LookupInput { Name = "32", SizeGroup = SizeGroup.Waist }, _ct)).IsSuccess);
        Assert.True((await Catalog.SaveAsync(LookupKind.Sizes, null, new LookupInput { Name = "32", SizeGroup = SizeGroup.Kids }, _ct)).IsSuccess);

        var duplicate = await Catalog.SaveAsync(LookupKind.Sizes, null, new LookupInput { Name = "32", SizeGroup = SizeGroup.Waist }, _ct);

        Assert.Equal("catalog.duplicate", Assert.Single(duplicate.Errors).Code);
    }

    [Theory]
    [InlineData("1E3A8A", false)]
    [InlineData("#1E3A8", false)]
    [InlineData("#GGGGGG", false)]
    [InlineData("#1e3a8a", true)]
    [InlineData("", true)]
    public async Task Swatch_colours_must_be_six_digit_hex(string hex, bool valid)
    {
        var result = await Catalog.SaveAsync(LookupKind.Colors, null, new LookupInput { Name = $"Colour {Guid.NewGuid():N}"[..20], HexCode = hex }, _ct);

        Assert.Equal(valid, result.IsSuccess);
    }

    [Fact]
    public async Task Hex_codes_are_stored_in_upper_case()
    {
        await Catalog.SaveAsync(LookupKind.Colors, null, new LookupInput { Name = "Navy", HexCode = "#1e3a8a" }, _ct);

        Assert.Equal("#1E3A8A", (await _host.Db.Colors.SingleAsync(_ct)).HexCode);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10000)]
    public async Task Display_order_is_range_checked(int order)
    {
        var result = await Catalog.SaveAsync(LookupKind.ItemGroups, null, new LookupInput { Name = "Men", SortOrder = order }, _ct);

        Assert.Equal("catalog.sort_order", Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task Overlong_and_blank_names_are_refused()
    {
        var blank = await Catalog.SaveAsync(LookupKind.Brands, null, new LookupInput { Name = "   " }, _ct);
        var tooLong = await Catalog.SaveAsync(LookupKind.Sizes, null, new LookupInput { Name = new string('X', CatalogLimits.SizeNameLength + 1) }, _ct);

        Assert.Equal("catalog.name_required", Assert.Single(blank.Errors).Code);
        Assert.Equal("catalog.name_too_long", Assert.Single(tooLong.Errors).Code);
    }

    [Fact]
    public async Task An_item_group_with_categories_cannot_be_removed()
    {
        var men = (await Catalog.SaveAsync(LookupKind.ItemGroups, null, new LookupInput { Name = "Men" }, _ct)).Value;
        var shirts = (await Catalog.SaveAsync(LookupKind.Categories, null, new LookupInput { Name = "Shirts", ItemGroupId = men }, _ct)).Value;

        var blocked = await Catalog.DeleteAsync(LookupKind.ItemGroups, men, _ct);
        Assert.Equal("catalog.group_in_use", Assert.Single(blocked.Errors).Code);

        Assert.True((await Catalog.DeleteAsync(LookupKind.Categories, shirts, _ct)).IsSuccess);
        Assert.True((await Catalog.DeleteAsync(LookupKind.ItemGroups, men, _ct)).IsSuccess);
    }

    [Fact]
    public async Task Removal_is_a_soft_delete_and_frees_the_name()
    {
        var id = (await Catalog.SaveAsync(LookupKind.Brands, null, new LookupInput { Name = "Shapla" }, _ct)).Value;

        Assert.True((await Catalog.DeleteAsync(LookupKind.Brands, id, _ct)).IsSuccess);

        Assert.Empty(await _host.Db.Brands.ToListAsync(_ct));
        Assert.True((await _host.Db.Brands.IgnoreQueryFilters([AppDbContext.SoftDeleteFilter]).SingleAsync(_ct)).IsDeleted);
        Assert.True((await Catalog.SaveAsync(LookupKind.Brands, null, new LookupInput { Name = "Shapla" }, _ct)).IsSuccess);
        Assert.Equal("catalog.not_found", Assert.Single((await Catalog.DeleteAsync(LookupKind.Brands, id, _ct)).Errors).Code);
    }

    [Fact]
    public async Task Lists_are_searched_by_name_and_paged()
    {
        for (var i = 1; i <= 30; i++)
        {
            await Catalog.SaveAsync(LookupKind.Brands, null, new LookupInput { Name = $"Brand {i:00}" }, _ct);
        }

        var firstPage = await Catalog.ListAsync(new LookupQuery(LookupKind.Brands), _ct);
        var search = await Catalog.ListAsync(new LookupQuery(LookupKind.Brands, "Brand 2"), _ct);

        Assert.Equal(30, firstPage.TotalCount);
        Assert.Equal(25, firstPage.Items.Count);
        Assert.Equal("Brand 01", firstPage.Items[0].Name);
        Assert.Equal(10, search.TotalCount); // Brand 20 … Brand 29
    }

    [Fact]
    public async Task Item_group_rows_count_their_categories()
    {
        var men = (await Catalog.SaveAsync(LookupKind.ItemGroups, null, new LookupInput { Name = "Men" }, _ct)).Value;
        await Catalog.SaveAsync(LookupKind.Categories, null, new LookupInput { Name = "Shirts", ItemGroupId = men }, _ct);
        var removed = (await Catalog.SaveAsync(LookupKind.Categories, null, new LookupInput { Name = "Hats", ItemGroupId = men }, _ct)).Value;
        await Catalog.DeleteAsync(LookupKind.Categories, removed, _ct);

        var row = Assert.Single((await Catalog.ListAsync(new LookupQuery(LookupKind.ItemGroups), _ct)).Items);

        Assert.Equal(1, row.CategoryCount);
    }
}
