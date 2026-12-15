using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Purchasing;

public sealed class PurchaseOrderDecisionPageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_manager_approves_from_the_order_page()
    {
        var (id, version) = await OrderAsync(PurchaseOrderStatus.PendingApproval);
        using var client = await SignedInAsync(Roles.Manager);
        var path = $"/Purchasing/Orders/{id}";

        var page = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
        Assert.Contains("Approve this order?", page, StringComparison.Ordinal);
        Assert.Contains($"formaction=\"/Purchasing/Orders/{id}/reject\"", page, StringComparison.Ordinal);

        var response = await client.SubmitAsync(path, $"{path}/approve", new Dictionary<string, string> { ["version"] = version.ToString(), ["reason"] = "Fine" });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var order = await factory.QueryAsync(db => db.PurchaseOrders.AsNoTracking().SingleAsync(p => p.Id == id, _ct));
        Assert.Equal((PurchaseOrderStatus.Approved, "Fine"), (order.Status, order.ApprovalNote));
        page = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
        Assert.Contains("Approved. The supplier can now see the order.", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rejecting_without_a_reason_is_refused_with_a_message()
    {
        var (id, version) = await OrderAsync(PurchaseOrderStatus.PendingApproval);
        using var client = await SignedInAsync(Roles.Admin);
        var path = $"/Purchasing/Orders/{id}";

        await client.SubmitAsync(path, $"{path}/reject", new Dictionary<string, string> { ["version"] = version.ToString(), ["reason"] = "" });

        Assert.Equal(PurchaseOrderStatus.PendingApproval, await factory.QueryAsync(db => db.PurchaseOrders.Where(p => p.Id == id).Select(p => p.Status).SingleAsync(_ct)));
        var page = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
        Assert.Contains("Give a reason for rejecting the order.", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Inventory_officers_cannot_approve_reject_or_cancel()
    {
        var (id, version) = await OrderAsync(PurchaseOrderStatus.PendingApproval);
        using var client = await SignedInAsync(Roles.InventoryOfficer);
        var path = $"/Purchasing/Orders/{id}";

        var page = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
        Assert.DoesNotContain("Approve this order?", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Cancel this order", page, StringComparison.Ordinal);

        foreach (var action in new[] { "approve", "reject", "cancel", "close" })
        {
            var response = await client.SubmitAsync(path, $"{path}/{action}", new Dictionary<string, string> { ["version"] = version.ToString(), ["reason"] = "x" });
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal(PurchaseOrderStatus.PendingApproval, await factory.QueryAsync(db => db.PurchaseOrders.Where(p => p.Id == id).Select(p => p.Status).SingleAsync(_ct)));
    }

    [Fact]
    public async Task A_manager_cancels_an_approved_order_with_a_reason()
    {
        var (id, version) = await OrderAsync(PurchaseOrderStatus.Approved);
        using var client = await SignedInAsync(Roles.Manager);
        var path = $"/Purchasing/Orders/{id}";
        Assert.Contains("Cancel this order", await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct), StringComparison.Ordinal);

        var response = await client.SubmitAsync(path, $"{path}/cancel", new Dictionary<string, string> { ["version"] = version.ToString(), ["reason"] = "Bought elsewhere" });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var order = await factory.QueryAsync(db => db.PurchaseOrders.AsNoTracking().SingleAsync(p => p.Id == id, _ct));
        Assert.Equal((PurchaseOrderStatus.Cancelled, "Bought elsewhere"), (order.Status, order.CancellationReason));
        var page = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
        Assert.DoesNotContain("Cancel this order", page, StringComparison.Ordinal);
        Assert.Contains("Bought elsewhere", page, StringComparison.Ordinal); // in the history
    }

    [Theory]
    [InlineData(PurchaseOrderStatus.PendingApproval)]
    [InlineData(PurchaseOrderStatus.Approved)]
    [InlineData(PurchaseOrderStatus.PartiallyReceived)]
    [InlineData(PurchaseOrderStatus.Cancelled)]
    public async Task Order_pages_in_every_state_contain_no_inline_code(PurchaseOrderStatus status)
    {
        var (id, _) = await OrderAsync(status);
        using var client = await SignedInAsync(Roles.Manager);

        var html = await client.GetStringAsync(new Uri($"/Purchasing/Orders/{id}", UriKind.Relative), _ct);

        Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        if (status == PurchaseOrderStatus.PartiallyReceived)
        {
            Assert.Contains("Close this order short", html, StringComparison.Ordinal);
        }
    }

    private Task<(int Id, Guid Version)> OrderAsync(PurchaseOrderStatus status) => factory.QueryAsync(async db =>
    {
        var code = "D" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var supplier = new Supplier { SupplierCode = code, SupplierName = "Supplier " + code };
        var category = await db.Categories.FirstAsync(c => c.SizeGroup == SizeGroup.Alpha && c.IsActive, _ct);
        var size = await db.Sizes.FirstAsync(s => s.Name == "M", _ct);
        var color = await db.Colors.FirstAsync(c => c.Name == "Navy", _ct);
        var product = new Product { Name = "Decision tee " + code, StyleCode = code, CategoryId = category.Id };
        product.Variants.Add(new ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = code + "-NVY-M" });
        db.Suppliers.Add(supplier);
        db.Products.Add(product);
        await db.SaveChangesAsync(_ct);

        var main = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        var received = status == PurchaseOrderStatus.PartiallyReceived ? 2 : 0;
        var order = new PurchaseOrder
        {
            PoNumber = "PO-T-" + code, SupplierId = supplier.Id, WarehouseId = main, OrderDate = new DateOnly(2026, 12, 15),
            Status = status, TotalAmount = 500m, Subtotal = 500m,
            CancellationReason = status == PurchaseOrderStatus.Cancelled ? "Test" : null,
        };
        order.Lines.Add(new PurchaseOrderLine { VariantId = product.Variants[0].Id, QuantityOrdered = 5, UnitCost = 100m, QuantityReceived = received, QuantityAccepted = received });
        db.PurchaseOrders.Add(order);
        await db.SaveChangesAsync(_ct);
        return (order.Id, order.Version);
    });

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"dec{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }
}
