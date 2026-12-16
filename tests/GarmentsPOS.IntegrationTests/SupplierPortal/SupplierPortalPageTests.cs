using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.SupplierPortal;

/// <summary>End-to-end supplier isolation: a supplier login sees only its own approved orders; everything else is 404.</summary>
public sealed class SupplierPortalPageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_supplier_sees_its_approved_order_with_items_but_not_internal_notes()
    {
        var supplier = await SupplierAsync();
        var id = await OrderAsync(supplier, PurchaseOrderStatus.Approved, approved: true, notes: "INTERNAL-NOTE-do-not-show");
        using var client = await SupplierClientAsync(supplier);

        var list = await client.GetStringAsync(new Uri("/Supplier/Orders", UriKind.Relative), _ct);
        var page = await client.GetStringAsync(new Uri($"/Supplier/Orders/{id}", UriKind.Relative), _ct);
        var dashboard = await client.GetStringAsync(new Uri("/Supplier", UriKind.Relative), _ct);

        Assert.Contains($"/Supplier/Orders/{id}", list, StringComparison.Ordinal);
        Assert.Contains("Awaiting your confirmation", page, StringComparison.Ordinal);
        Assert.Contains("-NVY-M", page, StringComparison.Ordinal);
        Assert.DoesNotContain("INTERNAL-NOTE-do-not-show", page, StringComparison.Ordinal);
        Assert.Contains("Awaiting your confirmation", dashboard, StringComparison.Ordinal);
        Assert.Contains("Recent purchase orders", dashboard, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PurchaseOrderStatus.Draft, false)]
    [InlineData(PurchaseOrderStatus.PendingApproval, false)]
    [InlineData(PurchaseOrderStatus.Rejected, false)]
    [InlineData(PurchaseOrderStatus.Cancelled, false)]
    public async Task Orders_never_approved_are_404_for_their_own_supplier(PurchaseOrderStatus status, bool approved)
    {
        var supplier = await SupplierAsync();
        var id = await OrderAsync(supplier, status, approved);
        using var client = await SupplierClientAsync(supplier);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri($"/Supplier/Orders/{id}", UriKind.Relative), _ct)).StatusCode);
        Assert.DoesNotContain($"/Supplier/Orders/{id}\"", await client.GetStringAsync(new Uri("/Supplier/Orders", UriKind.Relative), _ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_suppliers_order_is_404_and_never_listed()
    {
        var mine = await SupplierAsync();
        var theirs = await SupplierAsync();
        var theirOrder = await OrderAsync(theirs, PurchaseOrderStatus.Approved, approved: true);
        using var client = await SupplierClientAsync(mine);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri($"/Supplier/Orders/{theirOrder}", UriKind.Relative), _ct)).StatusCode);
        Assert.DoesNotContain($"/Supplier/Orders/{theirOrder}\"", await client.GetStringAsync(new Uri("/Supplier/Orders", UriKind.Relative), _ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Suppliers_cannot_reach_staff_purchasing_pages_or_other_data()
    {
        var supplier = await SupplierAsync();
        var id = await OrderAsync(supplier, PurchaseOrderStatus.Approved, approved: true);
        using var client = await SupplierClientAsync(supplier);

        foreach (var path in new[] { $"/Purchasing/Orders/{id}", "/Purchasing/Orders", "/People/Suppliers", "/Inventory/Stock", "/Catalog/Products" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(Roles.Manager)]
    [InlineData(Roles.Admin)]
    public async Task Staff_cannot_open_the_supplier_portal(string role)
    {
        var userName = $"stf{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

        var response = await client.GetAsync(new Uri("/Supplier/Orders", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_supplier_notification_opens_the_portal_page()
    {
        var supplier = await SupplierAsync();
        var id = await OrderAsync(supplier, PurchaseOrderStatus.Approved, approved: true);
        var (client, userId) = await SupplierClientWithIdAsync(supplier);
        using (client)
        {
            var notification = await factory.QueryAsync(async db =>
            {
                var n = new Notification { UserId = userId, Title = "New purchase order", Message = "Please confirm", Link = $"/Supplier/Orders/{id}", CreatedAt = DateTime.UtcNow };
                db.Notifications.Add(n);
                await db.SaveChangesAsync(_ct);
                return n.Id;
            });

            var response = await client.SubmitAsync("/Notifications", $"/Notifications/{notification}/open", new Dictionary<string, string>());

            Assert.Equal($"/Supplier/Orders/{id}", response.Headers.Location?.OriginalString);
        }
    }

    [Fact]
    public async Task Portal_pages_contain_no_inline_code()
    {
        var supplier = await SupplierAsync();
        var id = await OrderAsync(supplier, PurchaseOrderStatus.Cancelled, approved: true);
        using var client = await SupplierClientAsync(supplier);

        foreach (var path in new[] { "/Supplier", "/Supplier/Orders", $"/Supplier/Orders/{id}" })
        {
            var html = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    [Fact]
    public async Task A_supplier_confirms_its_order_from_the_page()
    {
        var supplier = await SupplierAsync();
        var id = await OrderAsync(supplier, PurchaseOrderStatus.Approved, approved: true);
        using var client = await SupplierClientAsync(supplier);
        var page = await client.GetStringAsync(new Uri($"/Supplier/Orders/{id}", UriKind.Relative), _ct);
        Assert.Contains("Can you deliver this order?", page, StringComparison.Ordinal);

        var response = await client.SubmitAsync($"/Supplier/Orders/{id}", $"/Supplier/Orders/{id}/confirm",
            new Dictionary<string, string> { ["version"] = (await VersionAsync(id)).ToString() });

        Assert.Equal($"/Supplier/Orders/{id}", response.Headers.Location?.OriginalString);
        Assert.Equal(PurchaseOrderStatus.SupplierConfirmed, await StatusAsync(id));
        var after = await client.GetStringAsync(new Uri($"/Supplier/Orders/{id}", UriKind.Relative), _ct);
        Assert.Contains("You confirmed this order", after, StringComparison.Ordinal);
        Assert.DoesNotContain("Can you deliver this order?", after, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_supplier_declines_with_a_reason_the_page_then_shows()
    {
        var supplier = await SupplierAsync();
        var id = await OrderAsync(supplier, PurchaseOrderStatus.Approved, approved: true);
        using var client = await SupplierClientAsync(supplier);

        await client.SubmitAsync($"/Supplier/Orders/{id}", $"/Supplier/Orders/{id}/decline",
            new Dictionary<string, string> { ["version"] = (await VersionAsync(id)).ToString(), ["reason"] = "Fabric out of stock" });

        Assert.Equal(PurchaseOrderStatus.SupplierRejected, await StatusAsync(id));
        Assert.Contains("You declined this order: Fabric out of stock.", await client.GetStringAsync(new Uri($"/Supplier/Orders/{id}", UriKind.Relative), _ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Answering_another_suppliers_order_is_404_and_changes_nothing()
    {
        var mine = await SupplierAsync();
        var theirs = await SupplierAsync();
        var myOrder = await OrderAsync(mine, PurchaseOrderStatus.Approved, approved: true);
        var theirOrder = await OrderAsync(theirs, PurchaseOrderStatus.Approved, approved: true);
        using var client = await SupplierClientAsync(mine);

        // A valid antiforgery token from the supplier's own page, posted at the other supplier's order.
        var response = await client.SubmitAsync($"/Supplier/Orders/{myOrder}", $"/Supplier/Orders/{theirOrder}/confirm",
            new Dictionary<string, string> { ["version"] = (await VersionAsync(theirOrder)).ToString() });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(PurchaseOrderStatus.Approved, await StatusAsync(theirOrder));
    }

    [Fact]
    public async Task An_answer_without_the_antiforgery_token_is_refused()
    {
        var supplier = await SupplierAsync();
        var id = await OrderAsync(supplier, PurchaseOrderStatus.Approved, approved: true);
        using var client = await SupplierClientAsync(supplier);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["version"] = (await VersionAsync(id)).ToString() });

        var response = await client.PostAsync(new Uri($"/Supplier/Orders/{id}/confirm", UriKind.Relative), content, _ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(PurchaseOrderStatus.Approved, await StatusAsync(id));
    }

    [Fact]
    public async Task Staff_cannot_answer_for_a_supplier()
    {
        var supplier = await SupplierAsync();
        var id = await OrderAsync(supplier, PurchaseOrderStatus.Approved, approved: true);
        var userName = $"stf{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.Manager);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

        var response = await client.SubmitAsync("/Notifications", $"/Supplier/Orders/{id}/confirm",
            new Dictionary<string, string> { ["version"] = (await VersionAsync(id)).ToString() });

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.Equal(PurchaseOrderStatus.Approved, await StatusAsync(id));
    }

    private Task<Guid> VersionAsync(int id) => factory.QueryAsync(db => db.PurchaseOrders.Where(p => p.Id == id).Select(p => p.Version).SingleAsync(_ct));

    private Task<PurchaseOrderStatus> StatusAsync(int id) => factory.QueryAsync(db => db.PurchaseOrders.Where(p => p.Id == id).Select(p => p.Status).SingleAsync(_ct));

    private Task<int> SupplierAsync() => factory.QueryAsync(async db =>
    {
        var code = "S" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var supplier = new Supplier { SupplierCode = code, SupplierName = "Supplier " + code };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync(_ct);
        return supplier.Id;
    });

    private Task<int> OrderAsync(int supplierId, PurchaseOrderStatus status, bool approved, string? notes = null) => factory.QueryAsync(async db =>
    {
        var code = "O" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var category = await db.Categories.FirstAsync(c => c.SizeGroup == SizeGroup.Alpha && c.IsActive, _ct);
        var size = await db.Sizes.FirstAsync(s => s.Name == "M", _ct);
        var color = await db.Colors.FirstAsync(c => c.Name == "Navy", _ct);
        var product = new Product { Name = "Portal tee " + code, StyleCode = code, CategoryId = category.Id };
        product.Variants.Add(new ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = code + "-NVY-M" });
        db.Products.Add(product);
        await db.SaveChangesAsync(_ct);
        var main = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        var order = new PurchaseOrder
        {
            PoNumber = "PO-P-" + code, SupplierId = supplierId, WarehouseId = main, OrderDate = new DateOnly(2026, 12, 15), Status = status,
            ApprovedAt = approved ? DateTime.UtcNow : null, Notes = notes, TotalAmount = 500m, Subtotal = 500m,
        };
        order.Lines.Add(new PurchaseOrderLine { VariantId = product.Variants[0].Id, QuantityOrdered = 5, UnitCost = 100m });
        db.PurchaseOrders.Add(order);
        await db.SaveChangesAsync(_ct);
        return order.Id;
    });

    private async Task<HttpClient> SupplierClientAsync(int supplierId) => (await SupplierClientWithIdAsync(supplierId)).Client;

    private async Task<(HttpClient Client, string UserId)> SupplierClientWithIdAsync(int supplierId)
    {
        var userName = $"spl{Guid.NewGuid():N}"[..12];
        var user = await factory.CreateUserAsync(userName, Roles.Supplier, u => u.SupplierId = supplierId);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return (client, user.Id);
    }
}
