using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.IntegrationTests.Inventory;

public sealed class StockPageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(Roles.InventoryOfficer)]
    [InlineData(Roles.Manager)]
    [InlineData(Roles.Admin)]
    public async Task Stock_pages_open_for_inventory_roles_without_inline_code(string role)
    {
        var productId = await StockedProductAsync();
        using var client = await SignedInAsync(role);

        foreach (var path in new[] { "/Inventory/Stock", $"/Inventory/Stock/{productId}", "/Inventory/Stock/movements", "/Inventory/Stock/low", "/Inventory/Stock?low=true" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {response.StatusCode}");
            var html = await response.Content.ReadAsStringAsync(_ct);
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    [Theory]
    [InlineData(Roles.SalesEmployee)]
    [InlineData(Roles.Supplier)]
    public async Task Sales_staff_and_suppliers_cannot_open_stock_pages(string role)
    {
        using var client = await SignedInAsync(role);

        foreach (var path in new[] { "/Inventory/Stock", "/Inventory/Stock/movements", "/Inventory/Stock/low" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_product_page_shows_quantities_by_warehouse_and_the_sidebar_marks_one_item()
    {
        var productId = await StockedProductAsync();
        using var client = await SignedInAsync(Roles.InventoryOfficer);

        var html = await client.GetStringAsync(new Uri($"/Inventory/Stock/{productId}", UriKind.Relative), _ct);
        Assert.Contains("7 units in all warehouses", html, StringComparison.Ordinal);
        Assert.Contains("gp-qty--low", html, StringComparison.Ordinal);
        Assert.Contains("gp-qty--out", html, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "aria-current=\"page\" title="));

        var low = await client.GetStringAsync(new Uri("/Inventory/Stock/low", UriKind.Relative), _ct);
        Assert.Contains("aria-current=\"page\" title=\"Low stock\"", low, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_product_returns_404()
    {
        using var client = await SignedInAsync(Roles.Manager);

        var response = await client.GetAsync(new Uri("/Inventory/Stock/987654", UriKind.Relative), _ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_inventory_dashboard_shows_real_stock_figures()
    {
        await StockedProductAsync();
        using var client = await SignedInAsync(Roles.InventoryOfficer);

        var html = await client.GetStringAsync(new Uri("/Inventory/Dashboard", UriKind.Relative), _ct);

        Assert.Contains("Units on hand", html, StringComparison.Ordinal);
        Assert.Contains("Recent stock movements", html, StringComparison.Ordinal);
        Assert.DoesNotContain("No stock recorded yet", html, StringComparison.Ordinal);
    }

    /// <summary>A product with M (2 units, low), L (5, low at reorder 5) and S (none, out) in the main store, posted as opening stock.</summary>
    private async Task<int> StockedProductAsync()
    {
        var code = "K" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var (productId, main, variants) = await factory.QueryAsync(async db =>
        {
            var category = await db.Categories.FirstAsync(c => c.SizeGroup == SizeGroup.Alpha && c.IsActive, _ct);
            var sizes = await db.Sizes.Where(s => s.Name == "S" || s.Name == "M" || s.Name == "L").ToListAsync(_ct);
            var color = await db.Colors.FirstAsync(c => c.Name == "Navy", _ct);
            var product = new Product { Name = "Stock tee " + code, StyleCode = code, CategoryId = category.Id };
            foreach (var size in sizes)
            {
                product.Variants.Add(new ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = $"{code}-NVY-{size.Name}", ReorderLevel = 5 });
            }

            db.Products.Add(product);
            await db.SaveChangesAsync(_ct);
            var mainId = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
            return (product.Id, mainId, product.Variants.ToDictionary(v => v.Sku[(code.Length + 5)..], v => v.Id));
        });

        await using var scope = factory.Services.CreateAsyncScope();
        var opening = scope.ServiceProvider.GetRequiredService<OpeningStockService>();
        var result = await opening.PostAsync(new OpeningStockInput(main, [new(variants["M"], 2), new(variants["L"], 5)]), _ct);
        Assert.True(result.IsSuccess);
        return productId;
    }

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"stk{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }
}
