using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Purchasing;

/// <summary>Receiving goods through the pages (PUR-04): who may receive, what posting does, and what is refused.</summary>
public sealed class GoodsReceiptPageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_inventory_officer_receives_a_delivery_and_sees_the_receipt()
    {
        var order = await OrderAsync(PurchaseOrderStatus.Approved);
        using var client = await SignedInAsync(Roles.InventoryOfficer);
        var orderPage = await client.GetStringAsync(new Uri($"/Purchasing/Orders/{order.Id}", UriKind.Relative), _ct);
        Assert.Contains($"/Purchasing/Receipts/new/{order.Id}", orderPage, StringComparison.Ordinal);
        var reason = await factory.QueryAsync(db => db.RejectionReasons.Where(r => r.Name == "Damaged").Select(r => r.Id).SingleAsync(_ct));

        var response = await client.SubmitAsync($"/Purchasing/Receipts/new/{order.Id}", $"/Purchasing/Receipts/new/{order.Id}", new Dictionary<string, string>
        {
            ["Version"] = order.Version.ToString(),
            ["SupplierInvoiceNumber"] = "CH-" + order.Id,
            ["Lines[0].PurchaseOrderLineId"] = order.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Lines[0].Accepted"] = "3",
            ["Lines[0].Rejected"] = "1",
            ["Lines[0].RejectionReasonId"] = reason.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var receiptUrl = response.Headers.Location!.OriginalString;
        Assert.StartsWith("/Purchasing/Receipts/", receiptUrl, StringComparison.Ordinal);
        var receipt = await client.GetStringAsync(new Uri(receiptUrl, UriKind.Relative), _ct);
        Assert.Contains("1 unit was rejected", receipt, StringComparison.Ordinal);
        Assert.Contains("Damaged", receipt, StringComparison.Ordinal);
        Assert.Equal(3, await factory.QueryAsync(db => db.StockBalances.Where(b => b.VariantId == order.VariantId).SumAsync(b => b.QuantityOnHand, _ct)));
        Assert.Contains("Goods received", await client.GetStringAsync(new Uri($"/Purchasing/Orders/{order.Id}", UriKind.Relative), _ct), StringComparison.Ordinal);
        Assert.Contains("CH-" + order.Id, await client.GetStringAsync(new Uri("/Purchasing/Receipts", UriKind.Relative), _ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Receiving_more_than_was_ordered_is_refused_on_the_page()
    {
        var order = await OrderAsync(PurchaseOrderStatus.SupplierConfirmed);
        using var client = await SignedInAsync(Roles.InventoryOfficer);

        var response = await client.SubmitAsync($"/Purchasing/Receipts/new/{order.Id}", $"/Purchasing/Receipts/new/{order.Id}", new Dictionary<string, string>
        {
            ["Version"] = order.Version.ToString(),
            ["Lines[0].PurchaseOrderLineId"] = order.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Lines[0].Accepted"] = "6",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("only 5 still to receive", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
        Assert.False(await factory.QueryAsync(db => db.GoodsReceipts.AnyAsync(g => g.PurchaseOrderId == order.Id, _ct)));
    }

    [Theory]
    [InlineData(Roles.SalesEmployee)]
    [InlineData(Roles.Admin)]
    public async Task Roles_without_receiving_cannot_open_or_post_the_form(string role)
    {
        var order = await OrderAsync(PurchaseOrderStatus.Approved);
        using var client = await SignedInAsync(role);

        var page = await client.GetAsync(new Uri($"/Purchasing/Receipts/new/{order.Id}", UriKind.Relative), _ct);
        var post = await client.SubmitAsync("/Notifications", $"/Purchasing/Receipts/new/{order.Id}", new Dictionary<string, string>
        {
            ["Version"] = order.Version.ToString(),
            ["Lines[0].PurchaseOrderLineId"] = order.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Lines[0].Accepted"] = "1",
        });

        Assert.StartsWith("http://localhost/Account/AccessDenied", page.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.StartsWith("http://localhost/Account/AccessDenied", post.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.False(await factory.QueryAsync(db => db.GoodsReceipts.AnyAsync(g => g.PurchaseOrderId == order.Id, _ct)));
    }

    [Fact]
    public async Task A_supplier_cannot_reach_receiving()
    {
        var order = await OrderAsync(PurchaseOrderStatus.Approved);
        var supplierId = await factory.QueryAsync(db => db.PurchaseOrders.Where(p => p.Id == order.Id).Select(p => p.SupplierId).SingleAsync(_ct));
        var userName = $"grs{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.Supplier, u => u.SupplierId = supplierId);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

        foreach (var path in new[] { $"/Purchasing/Receipts/new/{order.Id}", "/Purchasing/Receipts" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task An_order_that_is_not_receivable_sends_the_user_back_to_it()
    {
        var order = await OrderAsync(PurchaseOrderStatus.PendingApproval);
        using var client = await SignedInAsync(Roles.InventoryOfficer);

        var response = await client.GetAsync(new Uri($"/Purchasing/Receipts/new/{order.Id}", UriKind.Relative), _ct);

        Assert.Equal($"/Purchasing/Orders/{order.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/Purchasing/Receipts/new/999999", UriKind.Relative), _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/Purchasing/Receipts/999999", UriKind.Relative), _ct)).StatusCode);
    }

    [Fact]
    public async Task Receiving_pages_contain_no_inline_code()
    {
        var order = await OrderAsync(PurchaseOrderStatus.Approved);
        using var client = await SignedInAsync(Roles.Manager);
        var response = await client.SubmitAsync($"/Purchasing/Receipts/new/{order.Id}", $"/Purchasing/Receipts/new/{order.Id}", new Dictionary<string, string>
        {
            ["Version"] = order.Version.ToString(),
            ["Lines[0].PurchaseOrderLineId"] = order.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Lines[0].Accepted"] = "2",
        });
        var receipt = response.Headers.Location!.OriginalString;

        foreach (var path in new[] { $"/Purchasing/Receipts/new/{order.Id}", receipt, "/Purchasing/Receipts", $"/Purchasing/Orders/{order.Id}" })
        {
            var html = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    [Fact]
    public async Task Orders_and_receipts_print_as_A4_documents_without_internal_notes()
    {
        var order = await OrderAsync(PurchaseOrderStatus.Approved);
        await factory.QueryAsync(db => db.PurchaseOrders.Where(p => p.Id == order.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Notes, "Internal margin note"), _ct));
        using var client = await SignedInAsync(Roles.InventoryOfficer);
        var poNumber = await factory.QueryAsync(db => db.PurchaseOrders.Where(p => p.Id == order.Id).Select(p => p.PoNumber).SingleAsync(_ct));

        Assert.Contains($"/Purchasing/Orders/{order.Id}/print", await client.GetStringAsync(new Uri($"/Purchasing/Orders/{order.Id}", UriKind.Relative), _ct), StringComparison.Ordinal);
        var poPrint = await client.GetStringAsync(new Uri($"/Purchasing/Orders/{order.Id}/print", UriKind.Relative), _ct);
        Assert.Contains("Purchase order", poPrint, StringComparison.Ordinal);
        Assert.Contains(poNumber, poPrint, StringComparison.Ordinal);
        Assert.DoesNotContain("Internal margin note", poPrint, StringComparison.Ordinal);
        Assert.DoesNotContain("not an order", poPrint, StringComparison.Ordinal);

        var response = await client.SubmitAsync($"/Purchasing/Receipts/new/{order.Id}", $"/Purchasing/Receipts/new/{order.Id}", new Dictionary<string, string>
        {
            ["Version"] = order.Version.ToString(),
            ["SupplierInvoiceNumber"] = "PRN-" + order.Id,
            ["Lines[0].PurchaseOrderLineId"] = order.LineId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Lines[0].Accepted"] = "4",
        });
        var receiptUrl = response.Headers.Location!.OriginalString;
        Assert.Contains(receiptUrl + "/print", await client.GetStringAsync(new Uri(receiptUrl, UriKind.Relative), _ct), StringComparison.Ordinal);
        var grnPrint = await client.GetStringAsync(new Uri(receiptUrl + "/print", UriKind.Relative), _ct);
        Assert.Contains("Goods received note", grnPrint, StringComparison.Ordinal);
        Assert.Contains("PRN-" + order.Id, grnPrint, StringComparison.Ordinal);
        Assert.Contains(poNumber, grnPrint, StringComparison.Ordinal);

        foreach (var html in new[] { poPrint, grnPrint })
        {
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/Purchasing/Orders/999999/print", UriKind.Relative), _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/Purchasing/Receipts/999999/print", UriKind.Relative), _ct)).StatusCode);
    }

    [Fact]
    public async Task An_unapproved_order_prints_marked_as_not_an_order()
    {
        var order = await OrderAsync(PurchaseOrderStatus.PendingApproval);
        using var client = await SignedInAsync(Roles.Manager);

        var html = await client.GetStringAsync(new Uri($"/Purchasing/Orders/{order.Id}/print", UriKind.Relative), _ct);

        Assert.Contains("Awaiting approval: not an order yet", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lists_filter_by_date_and_print_pages_are_staff_only()
    {
        var order = await OrderAsync(PurchaseOrderStatus.Approved);
        using var client = await SignedInAsync(Roles.Manager);
        var poNumber = await factory.QueryAsync(db => db.PurchaseOrders.Where(p => p.Id == order.Id).Select(p => p.PoNumber).SingleAsync(_ct));

        var rowLink = $"href=\"/Purchasing/Orders/{order.Id}\"";
        Assert.Contains(rowLink, await client.GetStringAsync(new Uri($"/Purchasing/Orders?from=2026-12-16&to=2026-12-16&q={poNumber}", UriKind.Relative), _ct), StringComparison.Ordinal);
        var outside = await client.GetStringAsync(new Uri($"/Purchasing/Orders?from=2026-12-17&q={poNumber}", UriKind.Relative), _ct);
        Assert.DoesNotContain(rowLink, outside, StringComparison.Ordinal);
        Assert.Contains("No purchase orders match", outside, StringComparison.Ordinal);
        Assert.Contains("value=\"2026-12-17\"", outside, StringComparison.Ordinal);
        Assert.Contains("No receipts match", await client.GetStringAsync(new Uri("/Purchasing/Receipts?from=2000-01-01&to=2000-01-02", UriKind.Relative), _ct), StringComparison.Ordinal);

        var supplierId = await factory.QueryAsync(db => db.PurchaseOrders.Where(p => p.Id == order.Id).Select(p => p.SupplierId).SingleAsync(_ct));
        var userName = $"grp{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.Supplier, u => u.SupplierId = supplierId);
        using var supplier = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await supplier.SignInAsync(userName, SqliteWebApplicationFactory.Password);
        var denied = await supplier.GetAsync(new Uri($"/Purchasing/Orders/{order.Id}/print", UriKind.Relative), _ct);
        Assert.StartsWith("http://localhost/Account/AccessDenied", denied.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    private Task<(int Id, Guid Version, int LineId, int VariantId)> OrderAsync(PurchaseOrderStatus status) => factory.QueryAsync(async db =>
    {
        var code = "G" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var supplier = new Supplier { SupplierCode = code, SupplierName = "Supplier " + code };
        var category = await db.Categories.FirstAsync(c => c.SizeGroup == SizeGroup.Alpha && c.IsActive, _ct);
        var size = await db.Sizes.FirstAsync(s => s.Name == "M", _ct);
        var color = await db.Colors.FirstAsync(c => c.Name == "Navy", _ct);
        var product = new Product { Name = "Receiving tee " + code, StyleCode = code, CategoryId = category.Id };
        product.Variants.Add(new ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = code + "-NVY-M" });
        db.Suppliers.Add(supplier);
        db.Products.Add(product);
        await db.SaveChangesAsync(_ct);

        var main = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        var order = new PurchaseOrder
        {
            PoNumber = "PO-G-" + code, SupplierId = supplier.Id, WarehouseId = main, OrderDate = new DateOnly(2026, 12, 16),
            Status = status, ApprovedAt = status == PurchaseOrderStatus.PendingApproval ? null : DateTime.UtcNow, TotalAmount = 500m, Subtotal = 500m,
        };
        order.Lines.Add(new PurchaseOrderLine { VariantId = product.Variants[0].Id, QuantityOrdered = 5, UnitCost = 100m });
        db.PurchaseOrders.Add(order);
        await db.SaveChangesAsync(_ct);
        return (order.Id, order.Version, order.Lines[0].Id, product.Variants[0].Id);
    });

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"grn{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }
}
