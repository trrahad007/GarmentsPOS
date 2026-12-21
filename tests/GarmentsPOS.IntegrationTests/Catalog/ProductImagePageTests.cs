using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Catalog;

/// <summary>CAT-04 end to end: upload through the product page, see it in the list and the POS search, and who may do what.</summary>
public sealed partial class ProductImagePageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 1, 2, 3, 4];

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_manager_uploads_a_photo_that_staff_see_on_the_product_list_and_the_photo_is_sent_safely()
    {
        var productId = await ProductAsync();
        using var manager = await SignedInAsync(Roles.Manager);

        var upload = await UploadAsync(manager, productId, Png, "front.html");
        Assert.Equal(HttpStatusCode.Redirect, upload.StatusCode);

        var image = await factory.QueryAsync(db => db.ProductImages.Where(i => i.ProductId == productId).Select(i => new { i.Id, i.FilePath, i.IsPrimary }).SingleAsync(_ct));
        Assert.True(image.IsPrimary);
        Assert.Matches("^products/[0-9a-f]{32}\\.png$", image.FilePath); // the uploader's file name is never used
        Assert.True(File.Exists(Path.Combine(factory.UploadsPath, "products", Path.GetFileName(image.FilePath))));

        var details = await manager.GetStringAsync(new Uri($"/Catalog/Products/{productId}", UriKind.Relative), _ct);
        Assert.Contains("Photo added.", details, StringComparison.Ordinal);
        Assert.Contains($"/Catalog/Products/images/{Id(image.Id)}", details, StringComparison.Ordinal);
        Assert.Contains("Main photo", details, StringComparison.Ordinal);

        using var sales = await SignedInAsync(Roles.SalesEmployee);
        var list = await sales.GetStringAsync(new Uri("/Catalog/Products", UriKind.Relative), _ct);
        Assert.Contains($"/Catalog/Products/images/{Id(image.Id)}", list, StringComparison.Ordinal);
        var served = await sales.GetAsync(new Uri($"/Catalog/Products/images/{Id(image.Id)}", UriKind.Relative), _ct);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("image/png", served.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", served.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(Png, await served.Content.ReadAsByteArrayAsync(_ct));

        using var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var refused = await anonymous.GetAsync(new Uri($"/Catalog/Products/images/{Id(image.Id)}", UriKind.Relative), _ct);
        Assert.Equal(HttpStatusCode.Redirect, refused.StatusCode); // to sign-in: photos are not public files
    }

    [Fact]
    public async Task A_file_that_is_not_an_image_is_refused_with_a_message_and_nothing_is_stored()
    {
        var productId = await ProductAsync();
        using var manager = await SignedInAsync(Roles.Manager);

        var upload = await UploadAsync(manager, productId, "<svg onload=alert(1)>"u8.ToArray(), "photo.png");

        Assert.Equal(HttpStatusCode.Redirect, upload.StatusCode);
        var details = await manager.GetStringAsync(new Uri($"/Catalog/Products/{productId}", UriKind.Relative), _ct);
        Assert.Contains("Upload a JPEG, PNG or WebP photo.", details, StringComparison.Ordinal);
        Assert.False(await factory.QueryAsync(db => db.ProductImages.AnyAsync(i => i.ProductId == productId, _ct)));
    }

    [Fact]
    public async Task Staff_without_catalog_manage_see_photos_but_get_no_upload_form_and_cannot_post_one()
    {
        var productId = await ProductAsync();
        using var officer = await SignedInAsync(Roles.InventoryOfficer);

        var details = await officer.GetStringAsync(new Uri($"/Catalog/Products/{productId}", UriKind.Relative), _ct);
        Assert.DoesNotContain("Upload photo", details, StringComparison.Ordinal);

        var upload = await UploadAsync(officer, productId, Png, "a.png");
        Assert.StartsWith("http://localhost/Account/AccessDenied", upload.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.False(await factory.QueryAsync(db => db.ProductImages.AnyAsync(i => i.ProductId == productId, _ct)));
    }

    [Fact]
    public async Task Removing_a_photo_deletes_its_file_and_an_unknown_photo_is_not_found()
    {
        var productId = await ProductAsync();
        using var manager = await SignedInAsync(Roles.Manager);
        await UploadAsync(manager, productId, Png, "a.png");
        var image = await factory.QueryAsync(db => db.ProductImages.Where(i => i.ProductId == productId).Select(i => new { i.Id, i.FilePath }).SingleAsync(_ct));

        var remove = await manager.SubmitAsync($"/Catalog/Products/{productId}", $"/Catalog/Products/{productId}/images/{Id(image.Id)}/delete", new Dictionary<string, string>());

        Assert.Equal(HttpStatusCode.Redirect, remove.StatusCode);
        Assert.False(await factory.QueryAsync(db => db.ProductImages.AnyAsync(i => i.Id == image.Id, _ct)));
        Assert.False(File.Exists(Path.Combine(factory.UploadsPath, "products", Path.GetFileName(image.FilePath))));
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(new Uri($"/Catalog/Products/images/{Id(image.Id)}", UriKind.Relative), _ct)).StatusCode);
    }

    private async Task<HttpResponseMessage> UploadAsync(HttpClient client, int productId, byte[] bytes, string fileName)
    {
        var page = await client.GetStringAsync(new Uri($"/Catalog/Products/{productId}", UriKind.Relative), _ct);
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(HtmlForms.AntiforgeryToken(page)), "__RequestVerificationToken");
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "File", fileName);
        return await client.PostAsync(new Uri($"/Catalog/Products/{productId}/images", UriKind.Relative), form, _ct);
    }

    private async Task<int> ProductAsync()
    {
        var code = "P" + NonAlnum().Replace(Guid.NewGuid().ToString("N").ToUpperInvariant(), string.Empty)[..8];
        return await factory.QueryAsync(async db =>
        {
            var category = await db.Categories.Where(c => c.SizeGroup == Domain.Catalog.SizeGroup.Alpha && c.IsActive).Select(c => c.Id).FirstAsync(_ct);
            var size = await db.Sizes.FirstAsync(s => s.Name == "M", _ct);
            var color = await db.Colors.FirstAsync(c => c.Name == "Black", _ct);
            var product = new Domain.Catalog.Product { Name = "Photo tee", StyleCode = code, CategoryId = category, DefaultSellingPrice = 999m };
            product.Variants.Add(new Domain.Catalog.ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = $"{code}-BLC-M", SellingPrice = 999m });
            db.Products.Add(product);
            await db.SaveChangesAsync(_ct);
            return product.Id;
        });
    }

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex("[^A-Z0-9]")]
    private static partial Regex NonAlnum();

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"img{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }
}
