using GarmentsPOS.Application.Common.Files;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.UnitTests.Catalog;

public sealed class ProductImageServiceTests : IAsyncLifetime
{
    internal static readonly byte[] JpegHeader = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1];
    internal static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D];

    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _productId;
    private int _navy;
    private int _white;

    public async ValueTask InitializeAsync()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage]);
        var shirts = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        _productId = (await _host.Products.SaveAsync(null, new ProductInput
        {
            Name = "Oxford shirt", StyleCode = "OXF-001", CategoryId = shirts, Gender = Gender.Men, DefaultSellingPrice = 1450m,
        }, _ct)).Value;
        _navy = await _host.Db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).SingleAsync(_ct);
        _white = await _host.Db.Colors.Where(c => c.Name == "White").Select(c => c.Id).SingleAsync(_ct);
        var medium = await _host.Db.Sizes.Where(s => s.SizeGroup == SizeGroup.Alpha && s.Name == "M").Select(s => s.Id).SingleAsync(_ct);
        await _host.Products.GenerateVariantsAsync(_productId, new GenerateVariantsInput { SizeIds = [medium], ColorIds = [_navy] }, _ct);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private ProductImageService Images => _host.ProductImages;

    internal static byte[] Photo(byte[] header, int size = 2048)
    {
        var bytes = new byte[size];
        header.CopyTo(bytes, 0);
        return bytes;
    }

    private async Task<Upload> UploadAsync(byte[] bytes, int? colorId = null, int? productId = null)
    {
        var result = await Images.AddAsync(productId ?? _productId, new ProductImageUpload(new MemoryStream(bytes), bytes.Length, colorId), _ct);
        return result.IsSuccess ? new Upload(true, result.Value, null) : new Upload(false, 0, result.Errors[0].Code);
    }

    private sealed record Upload(bool IsSuccess, int Value, string? Code);

    [Fact]
    public async Task The_first_photo_is_stored_under_a_server_chosen_name_and_becomes_the_main_one()
    {
        var first = await UploadAsync(Photo(JpegHeader));
        var second = await UploadAsync(Photo(PngHeader), _navy);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        var rows = await _host.Db.ProductImages.AsNoTracking().OrderBy(i => i.SortOrder).ToListAsync(_ct);
        Assert.Collection(rows,
            i => { Assert.True(i.IsPrimary); Assert.Matches("^products/[0-9a-f]{32}\\.jpg$", i.FilePath); Assert.Null(i.ColorId); },
            i => { Assert.False(i.IsPrimary); Assert.EndsWith(".png", i.FilePath, StringComparison.Ordinal); Assert.Equal(_navy, i.ColorId); });
        Assert.Equal(2, _host.Files.Files.Count);

        var opened = await Images.OpenAsync(second.Value, _ct);
        Assert.NotNull(opened);
        Assert.Equal("image/png", opened.ContentType);
    }

    [Fact]
    public async Task Files_that_are_not_jpeg_png_or_webp_are_refused_whatever_they_are_called()
    {
        var html = "<html><script>alert(1)</script></html>"u8.ToArray();
        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray();

        Assert.Equal("image.type", (await UploadAsync(html)).Code);
        Assert.Equal("image.type", (await UploadAsync(svg)).Code);
        Assert.Empty(_host.Files.Files);
        Assert.False(await _host.Db.ProductImages.AnyAsync(_ct));
    }

    [Fact]
    public async Task Size_count_and_colour_limits_are_enforced()
    {
        Assert.Equal("image.too_large", (await UploadAsync(Photo(JpegHeader, (int)ProductImageService.MaxBytes + 1))).Code);
        Assert.Equal("image.empty", (await UploadAsync([])).Code);
        Assert.Equal("image.color", (await UploadAsync(Photo(JpegHeader), _white)).Code); // the product has no white variant

        for (var i = 0; i < ProductImageService.MaxImages; i++)
        {
            Assert.True((await UploadAsync(Photo(JpegHeader))).IsSuccess);
        }

        Assert.Equal("image.limit", (await UploadAsync(Photo(JpegHeader))).Code);
        Assert.Equal(ProductImageService.MaxImages, _host.Files.Files.Count);
    }

    [Fact]
    public async Task A_length_that_understates_the_upload_does_not_get_past_the_size_limit()
    {
        var bytes = Photo(JpegHeader, (int)ProductImageService.MaxBytes + 10);

        var result = await Images.AddAsync(_productId, new ProductImageUpload(new MemoryStream(bytes), 100, null), _ct);

        Assert.Equal("image.too_large", Assert.Single(result.Errors).Code);
        Assert.Empty(_host.Files.Files);
    }

    [Fact]
    public async Task Without_catalog_manage_nothing_changes()
    {
        var id = (await UploadAsync(Photo(JpegHeader))).Value;
        _host.User.Permissions.Remove(Permissions.Catalog.Manage);

        Assert.Equal("image.not_allowed", (await UploadAsync(Photo(JpegHeader))).Code);
        Assert.Equal("image.not_allowed", Assert.Single((await Images.SetPrimaryAsync(_productId, id, _ct)).Errors).Code);
        Assert.Equal("image.not_allowed", Assert.Single((await Images.RemoveAsync(_productId, id, _ct)).Errors).Code);
        Assert.Single(_host.Files.Files);
    }

    [Fact]
    public async Task Choosing_a_main_photo_and_removing_the_main_one_keeps_exactly_one_main_photo()
    {
        var first = (await UploadAsync(Photo(JpegHeader))).Value;
        var second = (await UploadAsync(Photo(PngHeader))).Value;
        var third = (await UploadAsync(Photo(PngHeader))).Value;

        Assert.True((await Images.SetPrimaryAsync(_productId, third, _ct)).IsSuccess);
        Assert.Equal(third, (await Images.ListAsync(_productId, _ct))[0].Id);

        Assert.True((await Images.RemoveAsync(_productId, third, _ct)).IsSuccess);
        var left = await Images.ListAsync(_productId, _ct);
        Assert.Equal([first, second], left.Select(i => i.Id));
        Assert.True(left[0].IsPrimary);
        Assert.Single(left, i => i.IsPrimary);
        Assert.Equal(2, _host.Files.Files.Count);
    }

    [Fact]
    public async Task Photos_of_another_product_or_a_removed_product_are_not_found()
    {
        var photo = (await UploadAsync(Photo(JpegHeader))).Value;

        Assert.Equal("image.not_found", Assert.Single((await Images.RemoveAsync(_productId + 999, photo, _ct)).Errors).Code);
        Assert.Equal("image.product_not_found", (await UploadAsync(Photo(JpegHeader), productId: _productId + 999)).Code);

        Assert.True((await _host.Products.DeleteAsync(_productId, _ct)).IsSuccess);
        Assert.Null(await Images.OpenAsync(photo, _ct));
        Assert.Equal("image.product_not_found", (await UploadAsync(Photo(JpegHeader))).Code);
    }

    [Fact]
    public async Task The_product_list_shows_the_main_photo()
    {
        var first = (await UploadAsync(Photo(JpegHeader))).Value;
        var second = (await UploadAsync(Photo(PngHeader))).Value;
        Assert.Equal(first, (await _host.Products.ListAsync(new ProductQuery(null, null, ProductStatusFilter.All, null), _ct)).Items.Single().ImageId);

        await Images.SetPrimaryAsync(_productId, second, _ct);

        Assert.Equal(second, (await _host.Products.ListAsync(new ProductQuery(null, null, ProductStatusFilter.All, null), _ct)).Items.Single().ImageId);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xDB }, "jpg")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, "png")]
    [InlineData(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 1, 2, 3, 4, (byte)'W', (byte)'E', (byte)'B', (byte)'P' }, "webp")]
    [InlineData(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 1, 2, 3, 4, (byte)'W', (byte)'A', (byte)'V', (byte)'E' }, null)]
    [InlineData(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' }, null)]
    [InlineData(new byte[] { 0xFF, 0xD8 }, null)]
    public void Image_types_are_recognised_by_their_first_bytes(byte[] header, string? extension) =>
        Assert.Equal(extension, ImageFiles.Detect(header)?.Extension);
}
