using System.Globalization;
using System.Net;
using System.Text.Json;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Purchasing;

public sealed class PurchaseOrderPageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(Roles.InventoryOfficer)]
    [InlineData(Roles.Manager)]
    public async Task Staff_create_a_draft_with_lines_and_submit_it(string role)
    {
        var (supplierId, productId, variants) = await CatalogAsync();
        var main = await factory.QueryAsync(db => db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct));
        using var client = await SignedInAsync(role);

        var json = await client.GetStringAsync(new Uri($"/Purchasing/Orders/variants?productId={productId}", UriKind.Relative), _ct);
        using (var doc = JsonDocument.Parse(json))
        {
            Assert.Equal(2, doc.RootElement.GetArrayLength());
            Assert.True(doc.RootElement[0].TryGetProperty("suggestedCost", out _));
        }

        // Non-sequential keys, as the form's script produces them, plus one empty line that must be dropped.
        var create = await client.SubmitAsync("/Purchasing/Orders/new", "/Purchasing/Orders/new",
        [
            new("SupplierId", Id(supplierId)), new("WarehouseId", Id(main)), new("Notes", "Rush"),
            new("Lines.Index", "a"), new("Lines[a].VariantId", Id(variants[0])), new("Lines[a].Quantity", "12"), new("Lines[a].UnitCost", "180.5"),
            new("Lines.Index", "n7"), new("Lines[n7].VariantId", Id(variants[1])), new("Lines[n7].Quantity", ""), new("Lines[n7].UnitCost", "180.5"),
        ]);
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        var order = await factory.QueryAsync(db => db.PurchaseOrders.Include(p => p.Lines).AsNoTracking().SingleAsync(p => p.SupplierId == supplierId, _ct));
        Assert.Equal(PurchaseOrderStatus.Draft, order.Status);
        Assert.Equal(2166.00m, order.TotalAmount);
        Assert.Equal(variants[0], Assert.Single(order.Lines).VariantId);

        var details = $"/Purchasing/Orders/{order.Id}";
        var submit = await client.SubmitAsync(details, $"{details}/submit", new Dictionary<string, string> { ["version"] = order.Version.ToString() });
        Assert.Equal(HttpStatusCode.Redirect, submit.StatusCode);
        Assert.Equal(PurchaseOrderStatus.PendingApproval, await factory.QueryAsync(db => db.PurchaseOrders.Where(p => p.Id == order.Id).Select(p => p.Status).SingleAsync(_ct)));

        var page = await client.GetStringAsync(new Uri(details, UriKind.Relative), _ct);
        Assert.Contains("Submitted for approval.", page, StringComparison.Ordinal);
        Assert.DoesNotContain(">Edit<", page, StringComparison.Ordinal);
        var edit = await client.GetAsync(new Uri($"{details}/edit", UriKind.Relative), _ct);
        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode); // back to details: no longer editable
    }

    [Fact]
    public async Task A_client_cannot_set_the_total_or_the_status()
    {
        var (supplierId, _, variants) = await CatalogAsync();
        var main = await factory.QueryAsync(db => db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct));
        using var client = await SignedInAsync(Roles.Manager);

        await client.SubmitAsync("/Purchasing/Orders/new", "/Purchasing/Orders/new",
        [
            new("SupplierId", Id(supplierId)), new("WarehouseId", Id(main)),
            new("TotalAmount", "1"), new("Subtotal", "1"), new("Status", "Approved"),
            new("Lines.Index", "0"), new("Lines[0].VariantId", Id(variants[0])), new("Lines[0].Quantity", "2"), new("Lines[0].UnitCost", "500"),
        ]);

        var order = await factory.QueryAsync(db => db.PurchaseOrders.AsNoTracking().SingleAsync(p => p.SupplierId == supplierId, _ct));
        Assert.Equal((1000m, PurchaseOrderStatus.Draft), (order.TotalAmount, order.Status));
    }

    [Theory]
    [InlineData(Roles.SalesEmployee)]
    [InlineData(Roles.Supplier)]
    public async Task Sales_staff_and_suppliers_cannot_open_internal_purchase_orders(string role)
    {
        using var client = await SignedInAsync(role);

        foreach (var path in new[] { "/Purchasing/Orders", "/Purchasing/Orders/new", "/Purchasing/Orders/variants?productId=1" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Purchase_order_pages_contain_no_inline_code_blocked_by_the_CSP()
    {
        var (supplierId, _, variants) = await CatalogAsync();
        var id = await factory.QueryAsync(async db =>
        {
            var main = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
            var order = new PurchaseOrder { PoNumber = "PO-TEST-" + Guid.NewGuid().ToString("N")[..8], SupplierId = supplierId, WarehouseId = main, OrderDate = new DateOnly(2026, 12, 15) };
            order.Lines.Add(new PurchaseOrderLine { VariantId = variants[0], QuantityOrdered = 3, UnitCost = 100m });
            db.PurchaseOrders.Add(order);
            await db.SaveChangesAsync(_ct);
            return order.Id;
        });
        using var client = await SignedInAsync(Roles.Manager);

        foreach (var path in new[] { "/Purchasing/Orders", "/Purchasing/Orders/new", $"/Purchasing/Orders/{id}", $"/Purchasing/Orders/{id}/edit", "/Manager" })
        {
            var html = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    [Fact]
    public async Task An_unknown_order_returns_404()
    {
        using var client = await SignedInAsync(Roles.Manager);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/Purchasing/Orders/987654", UriKind.Relative), _ct)).StatusCode);
    }

    private async Task<(int SupplierId, int ProductId, int[] Variants)> CatalogAsync()
    {
        var code = "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        return await factory.QueryAsync(async db =>
        {
            var supplier = new Supplier { SupplierCode = code, SupplierName = "Supplier " + code };
            var category = await db.Categories.FirstAsync(c => c.SizeGroup == SizeGroup.Alpha && c.IsActive, _ct);
            var sizes = await db.Sizes.Where(s => s.Name == "M" || s.Name == "L").ToListAsync(_ct);
            var color = await db.Colors.FirstAsync(c => c.Name == "Navy", _ct);
            var product = new Product { Name = "Order tee " + code, StyleCode = code, CategoryId = category.Id };
            foreach (var size in sizes)
            {
                product.Variants.Add(new ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = $"{code}-NVY-{size.Name}" });
            }

            db.Suppliers.Add(supplier);
            db.Products.Add(product);
            await db.SaveChangesAsync(_ct);
            return (supplier.Id, product.Id, product.Variants.Select(v => v.Id).Order().ToArray());
        });
    }

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"pur{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }
}
