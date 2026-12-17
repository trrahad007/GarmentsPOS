using System.Net;
using System.Text.RegularExpressions;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Purchasing;

/// <summary>Purchase returns through HTTP (RET-02): request from a receipt, approve, mark sent, access.</summary>
public sealed partial class PurchaseReturnPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private Task<string> GetAsync(HttpClient client, string path) => client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);

    /// <summary>A receipt for 3 accepted at ৳200 (৳600 owed) and 1 rejected, the goods also in stock.</summary>
    private async Task<(int ReceiptId, int LineId, int RejectionId, int VariantId, string Grn)> ReceiptAsync()
    {
        var item = await new SalesTestData(factory, _ct).ItemAsync(price: 500m, stock: 5);
        var tag = Guid.NewGuid().ToString("N")[..6];
        return await factory.QueryAsync(async db =>
        {
            var warehouse = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
            var reason = await db.RejectionReasons.Select(r => r.Id).FirstAsync(_ct);
            var supplier = new Supplier { SupplierCode = $"SUP-{tag}", SupplierName = $"Supplier {tag}" };
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync(_ct);
            var order = new PurchaseOrder { PoNumber = $"PO-T-{tag}", SupplierId = supplier.Id, WarehouseId = warehouse, OrderDate = new DateOnly(2026, 12, 10), Status = PurchaseOrderStatus.Received };
            order.Lines.Add(new PurchaseOrderLine { VariantId = item.VariantId, QuantityOrdered = 4, UnitCost = 200m, QuantityReceived = 4, QuantityAccepted = 3 });
            db.PurchaseOrders.Add(order);
            await db.SaveChangesAsync(_ct);
            var receipt = new GoodsReceipt
            {
                GrnNumber = $"GRN-T-{tag}", PurchaseOrderId = order.Id, SupplierId = supplier.Id, WarehouseId = warehouse,
                ReceivedAt = DateTime.UtcNow, ReceivedOn = new DateOnly(2026, 12, 11), AcceptedTotal = 600m,
            };
            receipt.Lines.Add(new GoodsReceiptLine { PurchaseOrderLineId = order.Lines[0].Id, VariantId = item.VariantId, QuantityReceived = 4, QuantityAccepted = 3, QuantityRejected = 1, RejectionReasonId = reason, UnitCost = 200m });
            db.GoodsReceipts.Add(receipt);
            await db.SaveChangesAsync(_ct);
            var rejection = new Rejection
            {
                VariantId = item.VariantId, WarehouseId = warehouse, SourceType = RejectionSource.GoodsReceipt, SourceId = receipt.Id,
                SourceLineId = receipt.Lines[0].Id, Quantity = 1, RejectionReasonId = reason, RejectedAt = DateTime.UtcNow,
            };
            db.Rejections.Add(rejection);
            await db.SaveChangesAsync(_ct);
            return (receipt.Id, receipt.Lines[0].Id, rejection.Id, item.VariantId, receipt.GrnNumber);
        });
    }

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"pr{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);
        return client;
    }

    [Fact]
    public async Task An_officer_requests_a_manager_approves_and_the_officer_marks_it_sent()
    {
        var (receiptId, lineId, rejectionId, variantId, grn) = await ReceiptAsync();
        var form = $"/Purchasing/Returns/new/{receiptId}";
        string path;

        using (var officer = await SignedInAsync(Roles.InventoryOfficer))
        {
            Assert.Contains($"/Purchasing/Returns/new/{receiptId}", await GetAsync(officer, $"/Purchasing/Receipts/{receiptId}"), StringComparison.Ordinal);
            var page = await GetAsync(officer, form);
            Assert.Contains("Request return", page, StringComparison.Ordinal);
            Assert.DoesNotContain(" style=\"", page, StringComparison.OrdinalIgnoreCase);

            var refused = await officer.SubmitAsync(form, form, new Dictionary<string, string>
            {
                ["Lines[0].GoodsReceiptLineId"] = $"{lineId}", ["Lines[0].Quantity"] = "9", ["Reason"] = "Faulty",
            });
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            Assert.Contains("can go back", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync(_ct)), StringComparison.Ordinal);

            var created = await officer.SubmitAsync(form, form, new Dictionary<string, string>
            {
                ["Lines[0].GoodsReceiptLineId"] = $"{lineId}", ["Lines[0].Quantity"] = "2",
                ["Lines[1].GoodsReceiptLineId"] = $"{lineId}", ["Lines[1].RejectionId"] = $"{rejectionId}", ["Lines[1].Quantity"] = "1",
                ["Reason"] = "Colour runs after washing",
            });
            path = created.Headers.Location!.OriginalString;
            Assert.Matches("^/Purchasing/Returns/[0-9]+$", path);
            var details = await GetAsync(officer, path);
            Assert.Contains("Waiting for approval", details, StringComparison.Ordinal);
            Assert.DoesNotContain("Approve return", details, StringComparison.Ordinal);
        }

        using (var manager = await SignedInAsync(Roles.Manager))
        {
            Assert.Contains(grn, await GetAsync(manager, "/Purchasing/Returns?status=PendingApproval"), StringComparison.Ordinal);
            var page = await GetAsync(manager, path);
            var approved = await manager.SubmitAsync(path, $"{path}/approve", new Dictionary<string, string> { ["version"] = VersionPattern().Match(page).Groups[1].Value });
            Assert.Equal(path, approved.Headers.Location?.OriginalString);
        }

        Assert.Equal(3, await factory.QueryAsync(db => db.StockBalances.Where(b => b.VariantId == variantId).Select(b => b.QuantityOnHand).SingleAsync(_ct)));
        Assert.Equal(400m, await factory.QueryAsync(db => db.GoodsReceipts.Where(g => g.Id == receiptId).Select(g => g.ReturnedAmount).SingleAsync(_ct)));

        using (var officer = await SignedInAsync(Roles.InventoryOfficer))
        {
            var page = await GetAsync(officer, path);
            var sent = await officer.SubmitAsync(path, $"{path}/dispatch", new Dictionary<string, string>
            {
                ["version"] = VersionPattern().Match(page).Groups[1].Value, ["reference"] = "Challan 7781",
            });
            Assert.Equal(path, sent.Headers.Location?.OriginalString);
            Assert.Contains("Sent back", await GetAsync(officer, path), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Sales_staff_cannot_reach_purchase_returns()
    {
        var (receiptId, _, _, _, _) = await ReceiptAsync();
        using var client = await SignedInAsync(Roles.SalesEmployee);

        foreach (var path in new[] { "/Purchasing/Returns", $"/Purchasing/Returns/new/{receiptId}" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }

    [GeneratedRegex("name=\"version\" value=\"([^\"]+)\"")]
    private static partial Regex VersionPattern();
}
