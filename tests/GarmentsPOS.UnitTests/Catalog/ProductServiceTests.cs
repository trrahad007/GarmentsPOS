using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.UnitTests.Catalog;

public sealed class ProductServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _shirts;
    private int _jeans;

    public async ValueTask InitializeAsync()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit]);
        _shirts = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        _jeans = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Waist).Select(c => c.Id).FirstAsync(_ct);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private ProductService Products => _host.Products;

    private ProductInput Shirt(string code = "OXF-001", decimal price = 1450m) =>
        new() { Name = "Oxford shirt", StyleCode = code, CategoryId = _shirts, Gender = Gender.Men, DefaultSellingPrice = price };

    private async Task<int> CreateAsync(ProductInput? input = null) => (await Products.SaveAsync(null, input ?? Shirt(), _ct)).Value;

    private async Task<int[]> SizeIdsAsync(params string[] names) =>
        await _host.Db.Sizes.Where(s => s.SizeGroup == SizeGroup.Alpha && names.Contains(s.Name)).Select(s => s.Id).ToArrayAsync(_ct);

    private async Task<int[]> ColorIdsAsync(params string[] names) =>
        await _host.Db.Colors.Where(c => names.Contains(c.Name)).Select(c => c.Id).ToArrayAsync(_ct);

    [Fact]
    public async Task Style_codes_are_normalised_and_never_reused()
    {
        var id = await CreateAsync(Shirt(" oxf-001 "));
        Assert.Equal("OXF-001", (await _host.Db.Products.AsNoTracking().SingleAsync(p => p.Id == id, _ct)).StyleCode);

        Assert.True((await Products.DeleteAsync(id, _ct)).IsSuccess);
        var again = await Products.SaveAsync(null, Shirt("OXF-001"), _ct);

        Assert.Equal("product.style_code_taken", Assert.Single(again.Errors).Code);
    }

    [Theory]
    [InlineData("", "OXF-1", 10, "product.name")]
    [InlineData("Shirt", "x", 10, "product.style_code")]
    [InlineData("Shirt", "OXF-1", -1, "product.price")]
    [InlineData("Shirt", "OXF-1", 10.005, "product.price_precision")]
    public async Task Invalid_products_are_refused(string name, string code, decimal price, string error)
    {
        var result = await Products.SaveAsync(null, Shirt(code, price) with { Name = name }, _ct);

        Assert.Equal(error, Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task A_product_needs_an_active_category()
    {
        var category = await _host.Db.Categories.SingleAsync(c => c.Id == _shirts, _ct);
        category.IsActive = false;
        await _host.Db.SaveChangesAsync(_ct);

        var result = await Products.SaveAsync(null, Shirt(), _ct);

        Assert.Equal("product.category", Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task Generating_creates_every_size_and_colour_combination_with_skus()
    {
        var id = await CreateAsync();

        var result = await Products.GenerateVariantsAsync(id, new GenerateVariantsInput
        {
            SizeIds = await SizeIdsAsync("M", "L"),
            ColorIds = await ColorIdsAsync("Navy", "White"),
            ReorderLevel = 5,
        }, _ct);

        Assert.Equal(4, result.Value);
        var variants = await _host.Db.ProductVariants.AsNoTracking().Where(v => v.ProductId == id).ToListAsync(_ct);
        Assert.Equal(["OXF-001-NVY-L", "OXF-001-NVY-M", "OXF-001-WHT-L", "OXF-001-WHT-M"], variants.Select(v => v.Sku).Order());
        Assert.All(variants, v =>
        {
            Assert.Equal(1450m, v.SellingPrice);
            Assert.Equal(5, v.ReorderLevel);
            Assert.NotEqual(Guid.Empty, v.Version);
        });
    }

    [Fact]
    public async Task Generating_again_skips_existing_combinations()
    {
        var id = await CreateAsync();
        var navy = await ColorIdsAsync("Navy");
        await Products.GenerateVariantsAsync(id, new GenerateVariantsInput { SizeIds = await SizeIdsAsync("M"), ColorIds = navy }, _ct);

        var result = await Products.GenerateVariantsAsync(id, new GenerateVariantsInput { SizeIds = await SizeIdsAsync("M", "L"), ColorIds = navy }, _ct);

        Assert.Equal(1, result.Value);
        Assert.Equal(2, await _host.Db.ProductVariants.CountAsync(v => v.ProductId == id, _ct));
    }

    [Fact]
    public async Task Sizes_from_another_scale_are_refused()
    {
        var id = await CreateAsync();
        var waist = await _host.Db.Sizes.Where(s => s.SizeGroup == SizeGroup.Waist).Select(s => s.Id).FirstAsync(_ct);

        var result = await Products.GenerateVariantsAsync(id, new GenerateVariantsInput { SizeIds = [waist], ColorIds = await ColorIdsAsync("Navy") }, _ct);

        Assert.Equal("variant.options", Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task A_removed_variant_can_be_recreated_with_a_new_sku()
    {
        var id = await CreateAsync();
        var input = new GenerateVariantsInput { SizeIds = await SizeIdsAsync("M"), ColorIds = await ColorIdsAsync("Navy") };
        await Products.GenerateVariantsAsync(id, input, _ct);
        var first = await _host.Db.ProductVariants.AsNoTracking().SingleAsync(v => v.ProductId == id, _ct);
        Assert.True((await Products.RemoveVariantAsync(id, first.Id, _ct)).IsSuccess);

        Assert.Equal(1, (await Products.GenerateVariantsAsync(id, input, _ct)).Value);

        var skus = await _host.Db.ProductVariants.IgnoreQueryFilters().Where(v => v.ProductId == id).Select(v => v.Sku).ToListAsync(_ct);
        Assert.Equal(["OXF-001-NVY-M", "OXF-001-NVY-M-2"], skus.Order());
    }

    [Fact]
    public async Task Users_without_price_permission_cannot_change_prices_but_can_manage_variants()
    {
        var id = await CreateAsync();
        _host.User.Permissions.Remove(Permissions.Catalog.PricesEdit);
        var sizes = await SizeIdsAsync("M");
        var colors = await ColorIdsAsync("Navy");

        var pricey = await Products.GenerateVariantsAsync(id, new GenerateVariantsInput { SizeIds = sizes, ColorIds = colors, SellingPrice = 10m }, _ct);
        Assert.Equal("product.price_permission", Assert.Single(pricey.Errors).Code);

        Assert.Equal(1, (await Products.GenerateVariantsAsync(id, new GenerateVariantsInput { SizeIds = sizes, ColorIds = colors, SellingPrice = 1450m }, _ct)).Value);
        var view = (await Products.GetVariantAsync(id, (await _host.Db.ProductVariants.SingleAsync(_ct)).Id, _ct))!;

        var priceChange = await Products.UpdateVariantAsync(id, view.VariantId, view.Input with { SellingPrice = 999m }, _ct);
        Assert.Equal("product.price_permission", Assert.Single(priceChange.Errors).Code);

        var reorder = await Products.UpdateVariantAsync(id, view.VariantId, view.Input with { ReorderLevel = 12, Barcode = "4006381333931" }, _ct);
        Assert.True(reorder.IsSuccess);

        var productPrice = await Products.SaveAsync(id, Shirt(price: 1600m), _ct);
        Assert.Equal("product.price_permission", Assert.Single(productPrice.Errors).Code);
    }

    [Fact]
    public async Task Barcodes_are_unique_even_against_removed_variants()
    {
        var id = await CreateAsync();
        await Products.GenerateVariantsAsync(id, new GenerateVariantsInput { SizeIds = await SizeIdsAsync("M", "L"), ColorIds = await ColorIdsAsync("Navy") }, _ct);
        var views = await _host.Db.ProductVariants.AsNoTracking().OrderBy(v => v.Id).Select(v => v.Id).ToListAsync(_ct);
        var first = (await Products.GetVariantAsync(id, views[0], _ct))!;
        Assert.True((await Products.UpdateVariantAsync(id, first.VariantId, first.Input with { Barcode = "4006381333931" }, _ct)).IsSuccess);
        Assert.True((await Products.RemoveVariantAsync(id, first.VariantId, _ct)).IsSuccess);

        var second = (await Products.GetVariantAsync(id, views[1], _ct))!;
        var result = await Products.UpdateVariantAsync(id, second.VariantId, second.Input with { Barcode = "4006381333931" }, _ct);

        Assert.Equal("variant.barcode_taken", Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task A_stale_edit_is_refused_instead_of_overwriting_someone_elses_change()
    {
        var id = await CreateAsync();
        await Products.GenerateVariantsAsync(id, new GenerateVariantsInput { SizeIds = await SizeIdsAsync("M"), ColorIds = await ColorIdsAsync("Navy") }, _ct);
        var variantId = await _host.Db.ProductVariants.Select(v => v.Id).SingleAsync(_ct);
        var stale = (await Products.GetVariantAsync(id, variantId, _ct))!;

        Assert.True((await Products.UpdateVariantAsync(id, variantId, stale.Input with { ReorderLevel = 3 }, _ct)).IsSuccess);
        var result = await Products.UpdateVariantAsync(id, variantId, stale.Input with { ReorderLevel = 9 }, _ct);

        Assert.Equal("variant.changed", Assert.Single(result.Errors).Code);
        Assert.Equal(3, await _host.Db.ProductVariants.AsNoTracking().Select(v => v.ReorderLevel).SingleAsync(_ct));
    }

    [Fact]
    public async Task In_store_barcodes_fill_only_missing_codes()
    {
        var id = await CreateAsync();
        await Products.GenerateVariantsAsync(id, new GenerateVariantsInput { SizeIds = await SizeIdsAsync("M", "L"), ColorIds = await ColorIdsAsync("Navy") }, _ct);
        var ids = await _host.Db.ProductVariants.OrderBy(v => v.Id).Select(v => v.Id).ToListAsync(_ct);
        var first = (await Products.GetVariantAsync(id, ids[0], _ct))!;
        await Products.UpdateVariantAsync(id, ids[0], first.Input with { Barcode = "SUP-12345" }, _ct);

        Assert.Equal(1, (await Products.AssignInternalBarcodesAsync(id, _ct)).Value);
        Assert.Equal(0, (await Products.AssignInternalBarcodesAsync(id, _ct)).Value);

        var codes = await _host.Db.ProductVariants.AsNoTracking().OrderBy(v => v.Id).Select(v => v.Barcode).ToListAsync(_ct);
        Assert.Equal("SUP-12345", codes[0]);
        Assert.Equal(ProductCodes.InternalEan13(ids[1]), codes[1]);
    }

    [Fact]
    public async Task The_style_code_and_size_scale_are_locked_once_variants_exist()
    {
        var id = await CreateAsync();
        await Products.GenerateVariantsAsync(id, new GenerateVariantsInput { SizeIds = await SizeIdsAsync("M"), ColorIds = await ColorIdsAsync("Navy") }, _ct);

        var code = await Products.SaveAsync(id, Shirt("OXF-002"), _ct);
        var scale = await Products.SaveAsync(id, Shirt() with { CategoryId = _jeans }, _ct);

        Assert.Equal("product.style_code_locked", Assert.Single(code.Errors).Code);
        Assert.Equal("product.size_scale_locked", Assert.Single(scale.Errors).Code);
    }

    [Fact]
    public async Task Removing_a_product_soft_deletes_it_and_its_variants()
    {
        var id = await CreateAsync();
        await Products.GenerateVariantsAsync(id, new GenerateVariantsInput { SizeIds = await SizeIdsAsync("M", "L"), ColorIds = await ColorIdsAsync("Navy") }, _ct);

        Assert.True((await Products.DeleteAsync(id, _ct)).IsSuccess);

        Assert.False(await _host.Db.Products.AnyAsync(_ct));
        Assert.False(await _host.Db.ProductVariants.AnyAsync(_ct));
        Assert.Equal(2, await _host.Db.ProductVariants.IgnoreQueryFilters().CountAsync(v => v.IsDeleted, _ct));
    }

    [Fact]
    public async Task Search_finds_products_by_name_style_code_sku_and_barcode()
    {
        var id = await CreateAsync();
        await CreateAsync(Shirt("POL-010") with { Name = "Polo" });
        await Products.GenerateVariantsAsync(id, new GenerateVariantsInput { SizeIds = await SizeIdsAsync("M"), ColorIds = await ColorIdsAsync("Navy") }, _ct);
        await Products.AssignInternalBarcodesAsync(id, _ct);
        var barcode = await _host.Db.ProductVariants.Select(v => v.Barcode!).SingleAsync(_ct);

        foreach (var term in new[] { "Oxford", "OXF-001", "OXF-001-NVY-M", barcode })
        {
            var rows = await Products.ListAsync(new ProductQuery(term), _ct);
            Assert.Equal("Oxford shirt", Assert.Single(rows.Items).Name);
        }

        var all = await Products.ListAsync(new ProductQuery(), _ct);
        Assert.Equal(2, all.TotalCount);
        var oxford = all.Items.Single(r => r.StyleCode == "OXF-001");
        Assert.Equal(1, oxford.VariantCount);
        Assert.Equal(1450m, oxford.MinPrice);
    }

    [Fact]
    public async Task Lookups_used_by_products_cannot_be_removed()
    {
        var id = await CreateAsync();
        var navy = await ColorIdsAsync("Navy");
        await Products.GenerateVariantsAsync(id, new GenerateVariantsInput { SizeIds = await SizeIdsAsync("M"), ColorIds = navy }, _ct);

        var colour = await _host.Catalog.DeleteAsync(LookupKind.Colors, navy[0], _ct);
        var category = await _host.Catalog.DeleteAsync(LookupKind.Categories, _shirts, _ct);

        Assert.Equal("catalog.in_use", Assert.Single(colour.Errors).Code);
        Assert.Contains("1 product variant", colour.Errors[0].Message, StringComparison.Ordinal);
        Assert.Equal("catalog.in_use", Assert.Single(category.Errors).Code);
    }
}
