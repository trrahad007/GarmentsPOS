using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Catalog;

public sealed partial class ProductPageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_manager_creates_a_product_generates_variants_and_assigns_barcodes()
    {
        using var client = await SignedInAsync(Roles.Manager);
        var code = NewCode();
        var categoryId = await AlphaCategoryAsync();

        var create = await client.SubmitAsync("/Catalog/Products/new", "/Catalog/Products/new", new Dictionary<string, string>
        {
            ["Name"] = "Linen kurta",
            ["StyleCode"] = code.ToLowerInvariant(),
            ["CategoryId"] = Id(categoryId),
            ["Gender"] = "Men",
            ["DefaultSellingPrice"] = "2150.00",
            ["IsActive"] = "true",
        });
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        var productId = await factory.QueryAsync(db => db.Products.Where(p => p.StyleCode == code).Select(p => p.Id).SingleAsync(_ct));
        Assert.Equal($"/Catalog/Products/{productId}", create.Headers.Location?.OriginalString);

        var details = await client.GetStringAsync(new Uri($"/Catalog/Products/{productId}", UriKind.Relative), _ct);
        Assert.Contains("No variants yet", details, StringComparison.Ordinal);
        Assert.Contains("data-gp-matrix", details, StringComparison.Ordinal);

        var sizes = await factory.QueryAsync(db => db.Sizes.Where(s => s.Name == "M" || s.Name == "L").Select(s => s.Id).ToListAsync(_ct));
        var navy = await factory.QueryAsync(db => db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).SingleAsync(_ct));
        var form = new List<KeyValuePair<string, string>>(sizes.Select(s => new KeyValuePair<string, string>("SizeIds", Id(s))))
        {
            new("ColorIds", Id(navy)),
            new("SellingPrice", "2150.00"),
            new("ReorderLevel", "4"),
        };
        var generate = await client.SubmitAsync($"/Catalog/Products/{productId}", $"/Catalog/Products/{productId}/variants/generate", form);
        Assert.Equal(HttpStatusCode.Redirect, generate.StatusCode);

        details = await client.GetStringAsync(new Uri($"/Catalog/Products/{productId}", UriKind.Relative), _ct);
        Assert.Contains("Added 2 variants.", details, StringComparison.Ordinal);
        Assert.Contains($"{code}-NVY-M", details, StringComparison.Ordinal);
        Assert.Contains($"{code}-NVY-L", details, StringComparison.Ordinal);
        Assert.Contains("৳2,150.00", WebUtility.HtmlDecode(details), StringComparison.Ordinal);

        var barcodes = await client.SubmitAsync($"/Catalog/Products/{productId}", $"/Catalog/Products/{productId}/variants/barcodes", new Dictionary<string, string>());
        Assert.Equal(HttpStatusCode.Redirect, barcodes.StatusCode);
        var codes = await factory.QueryAsync(db => db.ProductVariants.Where(v => v.ProductId == productId).Select(v => v.Barcode).ToListAsync(_ct));
        Assert.All(codes, c => Assert.Matches("^200\\d{10}$", c!));

        var list = await client.GetStringAsync(new Uri($"/Catalog/Products?q={code}", UriKind.Relative), _ct);
        Assert.Contains("Linen kurta", list, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_inventory_officer_manages_variants_but_cannot_change_prices_or_products()
    {
        var (productId, variantId) = await ProductWithVariantAsync();
        using var client = await SignedInAsync(Roles.InventoryOfficer);

        var details = await client.GetStringAsync(new Uri($"/Catalog/Products/{productId}", UriKind.Relative), _ct);
        Assert.DoesNotContain("Edit product", details, StringComparison.Ordinal);
        Assert.Contains("Add sizes and colours", details, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(new Uri($"/Catalog/Products/{productId}/edit", UriKind.Relative), _ct)).StatusCode);

        var editPath = $"/Catalog/Products/{productId}/variants/{variantId}/edit";
        var version = await factory.QueryAsync(db => db.ProductVariants.Where(v => v.Id == variantId).Select(v => v.Version).SingleAsync(_ct));
        var priceChange = await client.SubmitAsync(editPath, editPath, new Dictionary<string, string>
        {
            ["Version"] = version.ToString(),
            ["SellingPrice"] = "1.00",
            ["ReorderLevel"] = "7",
            ["IsActive"] = "true",
        });
        Assert.Equal(HttpStatusCode.OK, priceChange.StatusCode);
        Assert.Contains("permission to change selling prices", await priceChange.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);

        var reorder = await client.SubmitAsync(editPath, editPath, new Dictionary<string, string>
        {
            ["Version"] = version.ToString(),
            ["SellingPrice"] = "999.00",
            ["ReorderLevel"] = "7",
            ["Barcode"] = $"SUP-{Guid.NewGuid():N}"[..14],
            ["IsActive"] = "true",
        });
        Assert.Equal(HttpStatusCode.Redirect, reorder.StatusCode);
        var saved = await factory.QueryAsync(db => db.ProductVariants.Where(v => v.Id == variantId).Select(v => new { v.SellingPrice, v.ReorderLevel }).SingleAsync(_ct));
        Assert.Equal(999m, saved.SellingPrice);
        Assert.Equal(7, saved.ReorderLevel);
    }

    [Fact]
    public async Task Sales_staff_can_look_products_up_but_not_change_variants()
    {
        var (productId, variantId) = await ProductWithVariantAsync();
        using var client = await SignedInAsync(Roles.SalesEmployee);

        var details = await client.GetStringAsync(new Uri($"/Catalog/Products/{productId}", UriKind.Relative), _ct);
        Assert.DoesNotContain("Add sizes and colours", details, StringComparison.Ordinal);

        var response = await client.GetAsync(new Uri($"/Catalog/Products/{productId}/variants/{variantId}/edit", UriKind.Relative), _ct);
        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Suppliers_cannot_open_products()
    {
        using var client = await SignedInAsync(Roles.Supplier);

        var response = await client.GetAsync(new Uri("/Catalog/Products", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_variant_of_another_product_returns_404()
    {
        var (_, variantId) = await ProductWithVariantAsync();
        var (otherProduct, _) = await ProductWithVariantAsync();
        using var client = await SignedInAsync(Roles.Manager);

        var response = await client.GetAsync(new Uri($"/Catalog/Products/{otherProduct}/variants/{variantId}/edit", UriKind.Relative), _ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Product_pages_contain_no_inline_code_blocked_by_the_CSP()
    {
        var (productId, variantId) = await ProductWithVariantAsync();
        using var client = await SignedInAsync(Roles.Manager);

        foreach (var path in new[] { "/Catalog/Products", "/Catalog/Products/new", $"/Catalog/Products/{productId}", $"/Catalog/Products/{productId}/edit", $"/Catalog/Products/{productId}/variants/{variantId}/edit" })
        {
            var html = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    private async Task<(int ProductId, int VariantId)> ProductWithVariantAsync()
    {
        var code = NewCode();
        var categoryId = await AlphaCategoryAsync();
        return await factory.QueryAsync(async db =>
        {
            var size = await db.Sizes.FirstAsync(s => s.Name == "M", _ct);
            var color = await db.Colors.FirstAsync(c => c.Name == "Black", _ct);
            var product = new Domain.Catalog.Product { Name = "Test tee", StyleCode = code, CategoryId = categoryId, DefaultSellingPrice = 999m };
            product.Variants.Add(new Domain.Catalog.ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = $"{code}-BLC-M", SellingPrice = 999m });
            db.Products.Add(product);
            await db.SaveChangesAsync(_ct);
            return (product.Id, product.Variants[0].Id);
        });
    }

    private Task<int> AlphaCategoryAsync() =>
        factory.QueryAsync(db => db.Categories.Where(c => c.SizeGroup == Domain.Catalog.SizeGroup.Alpha && c.IsActive).Select(c => c.Id).FirstAsync(_ct));

    private static string NewCode() => "T" + NonAlnum().Replace(Guid.NewGuid().ToString("N").ToUpperInvariant(), string.Empty)[..8];

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex("[^A-Z0-9]")]
    private static partial Regex NonAlnum();

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"prd{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }
}
