using System.Globalization;
using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Inventory;

public sealed class OpeningStockPageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_manager_posts_opening_stock_for_a_product()
    {
        var (productId, variants) = await ProductAsync();
        var main = await factory.QueryAsync(db => db.Warehouses.Where(w => w.Code == "MAIN").Select(w => w.Id).SingleAsync(_ct));
        using var client = await SignedInAsync(Roles.Manager);
        var path = $"/Inventory/OpeningStock/{productId}";

        var page = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
        Assert.Contains("Post opening stock", page, StringComparison.Ordinal);

        var response = await client.SubmitAsync(path, path, new Dictionary<string, string>
        {
            ["WarehouseId"] = Id(main),
            ["Lines[0].VariantId"] = Id(variants[0]),
            ["Lines[0].Quantity"] = "12",
            ["Lines[0].UnitCost"] = "250.50",
            ["Lines[1].VariantId"] = Id(variants[1]),
            ["Lines[1].Quantity"] = "",
            ["Notes"] = "Count",
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var rows = await factory.QueryAsync(db => db.StockTransactions.Where(t => variants.Contains(t.VariantId)).ToListAsync(_ct));
        var row = Assert.Single(rows);
        Assert.Equal((variants[0], main, 12, StockTransactionType.OpeningBalance, 250.50m), (row.VariantId, row.WarehouseId, row.QuantityChange, row.TransactionType, row.UnitCost));

        page = await client.GetStringAsync(new Uri(response.Headers.Location!.OriginalString, UriKind.Relative), _ct);
        Assert.Contains("Posted opening stock for 1 item (12 units) into Main Store.", page, StringComparison.Ordinal);
        Assert.Contains("Already entered", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_variant_of_another_product_cannot_be_posted_from_this_page()
    {
        var (productId, _) = await ProductAsync();
        var (_, otherVariants) = await ProductAsync();
        var main = await factory.QueryAsync(db => db.Warehouses.Where(w => w.Code == "MAIN").Select(w => w.Id).SingleAsync(_ct));
        using var client = await SignedInAsync(Roles.Admin);
        var path = $"/Inventory/OpeningStock/{productId}";

        var response = await client.SubmitAsync(path, path, new Dictionary<string, string>
        {
            ["WarehouseId"] = Id(main),
            ["Lines[0].VariantId"] = Id(otherVariants[0]),
            ["Lines[0].Quantity"] = "3",
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(await factory.QueryAsync(db => db.StockTransactions.AnyAsync(t => t.VariantId == otherVariants[0], _ct)));
    }

    [Theory]
    [InlineData(Roles.InventoryOfficer)]
    [InlineData(Roles.SalesEmployee)]
    public async Task Only_admins_and_managers_open_the_opening_stock_pages(string role)
    {
        using var client = await SignedInAsync(role);

        var response = await client.GetAsync(new Uri("/Inventory/OpeningStock", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Opening_stock_pages_contain_no_inline_code_blocked_by_the_CSP()
    {
        var (productId, _) = await ProductAsync();
        using var client = await SignedInAsync(Roles.Manager);

        foreach (var path in new[] { "/Inventory/OpeningStock", $"/Inventory/OpeningStock/{productId}" })
        {
            var html = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    private async Task<(int ProductId, int[] Variants)> ProductAsync()
    {
        var code = "O" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        return await factory.QueryAsync(async db =>
        {
            var category = await db.Categories.FirstAsync(c => c.SizeGroup == SizeGroup.Alpha && c.IsActive, _ct);
            var sizes = await db.Sizes.Where(s => s.Name == "M" || s.Name == "L").ToListAsync(_ct);
            var color = await db.Colors.FirstAsync(c => c.Name == "Black", _ct);
            var product = new Product { Name = "Opening tee " + code, StyleCode = code, CategoryId = category.Id, DefaultSellingPrice = 500m };
            foreach (var size in sizes)
            {
                product.Variants.Add(new ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = $"{code}-BLC-{size.Name}", SellingPrice = 500m });
            }

            db.Products.Add(product);
            await db.SaveChangesAsync(_ct);
            return (product.Id, product.Variants.Select(v => v.Id).Order().ToArray());
        });
    }

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"opn{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }
}
