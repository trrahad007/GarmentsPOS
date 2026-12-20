using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.SupplierPortal;

/// <summary>Supplier account (SUP-03): each supplier sees their own receipts, payments, returns and balance, nothing else.</summary>
public sealed class SupplierAccountPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<(int SupplierId, int ReceiptId, string Grn, string Payment)> SupplierWithHistoryAsync(decimal accepted, decimal paid, decimal returned)
    {
        var item = await new SalesTestData(factory, _ct).ItemAsync(price: 500m, stock: 1);
        var tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        return await factory.QueryAsync(async db =>
        {
            var warehouse = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
            var supplier = new Supplier { SupplierCode = $"SUP-{tag}", SupplierName = $"Supplier {tag}" };
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync(_ct);
            var order = new PurchaseOrder { PoNumber = $"PO-{tag}", SupplierId = supplier.Id, WarehouseId = warehouse, OrderDate = new DateOnly(2026, 12, 1), Status = PurchaseOrderStatus.Received, ApprovedAt = DateTime.UtcNow, Notes = $"Internal note {tag}" };
            order.Lines.Add(new PurchaseOrderLine { VariantId = item.VariantId, QuantityOrdered = 4, UnitCost = accepted / 4, QuantityReceived = 4, QuantityAccepted = 4 });
            db.PurchaseOrders.Add(order);
            await db.SaveChangesAsync(_ct);
            var receipt = new GoodsReceipt { GrnNumber = $"GRN-{tag}", PurchaseOrderId = order.Id, SupplierId = supplier.Id, WarehouseId = warehouse, ReceivedAt = DateTime.UtcNow, ReceivedOn = new DateOnly(2026, 12, 2), AcceptedTotal = accepted, PaidAmount = paid, ReturnedAmount = returned, SupplierInvoiceNumber = $"INV-{tag}" };
            receipt.Lines.Add(new GoodsReceiptLine { PurchaseOrderLineId = order.Lines[0].Id, VariantId = item.VariantId, QuantityReceived = 4, QuantityAccepted = 4, UnitCost = accepted / 4 });
            db.GoodsReceipts.Add(receipt);
            await db.SaveChangesAsync(_ct);
            var bank = await db.PaymentMethods.Where(m => m.Code == "BANK").Select(m => m.Id).SingleAsync(_ct);
            var payment = new Payment { PaymentNumber = $"PAY-{tag}", Direction = PaymentDirection.Outbound, PaymentMethodId = bank, TransactionReference = $"TX{tag}", Amount = paid, PaidAt = DateTime.UtcNow, Status = PaymentStatus.Posted, SupplierId = supplier.Id, Notes = $"Secret {tag}" };
            payment.Allocations.Add(new PaymentAllocation { GoodsReceiptId = receipt.Id, Amount = paid });
            db.Payments.Add(payment);
            await db.SaveChangesAsync(_ct);
            return (supplier.Id, receipt.Id, receipt.GrnNumber, payment.PaymentNumber);
        });
    }

    private async Task<HttpClient> PortalAsync(int supplierId)
    {
        var userName = $"sup{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.Supplier, u => u.SupplierId = supplierId);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);
        return client;
    }

    [Fact]
    public async Task Each_supplier_sees_only_their_own_account()
    {
        var mine = await SupplierWithHistoryAsync(accepted: 10_000m, paid: 6_000m, returned: 1_000m);
        var theirs = await SupplierWithHistoryAsync(accepted: 7_777m, paid: 1_111m, returned: 0m);
        using var portal = await PortalAsync(mine.SupplierId);

        var account = WebUtility.HtmlDecode(await portal.GetStringAsync(new Uri("/Supplier/Account", UriKind.Relative), _ct));
        Assert.Contains("৳3,000.00", account, StringComparison.Ordinal); // owed: 10,000 − 1,000 − 6,000
        Assert.Contains(mine.Grn, account, StringComparison.Ordinal);
        Assert.Contains(mine.Payment, account, StringComparison.Ordinal);
        Assert.DoesNotContain(theirs.Grn, account, StringComparison.Ordinal);
        Assert.DoesNotContain(theirs.Payment, account, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret", account, StringComparison.Ordinal);
        Assert.DoesNotContain("Internal note", account, StringComparison.Ordinal);
        Assert.DoesNotContain(" style=\"", account, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(HttpStatusCode.OK, (await portal.GetAsync(new Uri($"/Supplier/Account/receipts/{mine.ReceiptId}", UriKind.Relative), _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await portal.GetAsync(new Uri($"/Supplier/Account/receipts/{theirs.ReceiptId}", UriKind.Relative), _ct)).StatusCode);
        Assert.Contains("Owed to you", await portal.GetStringAsync(new Uri("/Supplier/Dashboard", UriKind.Relative), _ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Suppliers_print_their_own_orders_and_receipts_without_internal_notes()
    {
        var mine = await SupplierWithHistoryAsync(accepted: 4_000m, paid: 1_000m, returned: 0m);
        var theirs = await SupplierWithHistoryAsync(accepted: 2_000m, paid: 0m, returned: 0m);
        var myPo = "PO-" + mine.Grn[4..];
        var myOrder = await factory.QueryAsync(db => db.PurchaseOrders.Where(p => p.PoNumber == myPo).Select(p => p.Id).SingleAsync(_ct));
        var theirOrder = await factory.QueryAsync(db => db.PurchaseOrders.Where(p => p.SupplierId == theirs.SupplierId).Select(p => p.Id).SingleAsync(_ct));
        using var portal = await PortalAsync(mine.SupplierId);

        Assert.Contains($"/Supplier/Orders/{myOrder}/print", await portal.GetStringAsync(new Uri($"/Supplier/Orders/{myOrder}", UriKind.Relative), _ct), StringComparison.Ordinal);
        var order = WebUtility.HtmlDecode(await portal.GetStringAsync(new Uri($"/Supplier/Orders/{myOrder}/print", UriKind.Relative), _ct));
        Assert.Contains(myPo, order, StringComparison.Ordinal);
        Assert.Contains("Purchase order", order, StringComparison.Ordinal);
        Assert.DoesNotContain("Internal note", order, StringComparison.Ordinal);

        Assert.Contains($"/Supplier/Account/receipts/{mine.ReceiptId}/print", await portal.GetStringAsync(new Uri($"/Supplier/Account/receipts/{mine.ReceiptId}", UriKind.Relative), _ct), StringComparison.Ordinal);
        var receipt = WebUtility.HtmlDecode(await portal.GetStringAsync(new Uri($"/Supplier/Account/receipts/{mine.ReceiptId}/print", UriKind.Relative), _ct));
        Assert.Contains("Goods received note", receipt, StringComparison.Ordinal);
        Assert.Contains(mine.Grn, receipt, StringComparison.Ordinal);
        Assert.Contains("৳3,000.00", receipt, StringComparison.Ordinal); // still owed: 4,000 − 1,000

        foreach (var html in new[] { order, receipt })
        {
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await portal.GetAsync(new Uri($"/Supplier/Orders/{theirOrder}/print", UriKind.Relative), _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await portal.GetAsync(new Uri($"/Supplier/Account/receipts/{theirs.ReceiptId}/print", UriKind.Relative), _ct)).StatusCode);
    }

    [Fact]
    public async Task The_supplier_order_list_filters_by_order_date()
    {
        var mine = await SupplierWithHistoryAsync(accepted: 400m, paid: 0m, returned: 0m); // ordered 1 Dec 2026
        var myPo = "PO-" + mine.Grn[4..];
        using var portal = await PortalAsync(mine.SupplierId);

        Assert.Contains(myPo, await portal.GetStringAsync(new Uri("/Supplier/Orders?from=2026-12-01&to=2026-12-01", UriKind.Relative), _ct), StringComparison.Ordinal);
        var later = await portal.GetStringAsync(new Uri("/Supplier/Orders?from=2026-12-02", UriKind.Relative), _ct);
        Assert.DoesNotContain(myPo, later, StringComparison.Ordinal);
        Assert.Contains("No orders match", later, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Staff_cannot_open_the_supplier_account_pages()
    {
        var userName = $"stf{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.Manager);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);
        var response = await client.GetAsync(new Uri("/Supplier/Account", UriKind.Relative), _ct);
        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }
}
