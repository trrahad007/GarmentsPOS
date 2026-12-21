using System.Globalization;
using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.SupplierPortal;

/// <summary>
/// QA-02: two suppliers with a full history each (open order, received order and goods receipt, payment, dispatched
/// return, notification). Supplier A's every page is scanned for anything of supplier B's and for internal-only data
/// (notes, staff names, average cost); every id in the portal and in notifications is tried with B's ids, POSTs with a
/// valid antiforgery token; query-string tampering is tried. Own database per class.
/// </summary>
public sealed class SupplierIsolationTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private const string StaffName = "Staff Member Zaheer";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private sealed record History(
        int SupplierId, string Name, string Code, int OpenOrderId, string OpenPo, int ReceivedOrderId, string ReceivedPo, int ReceiptId, string Grn,
        string Invoice, string Payment, string PaymentReference, string ReturnNumber, string Tag, string UserId, long NotificationId)
    {
        /// <summary>Text that must never appear on another supplier's pages.</summary>
        public string[] Markers => [Name, Code, OpenPo, ReceivedPo, Grn, Invoice, Payment, PaymentReference, ReturnNumber, $"Return reason {Tag}", $"Notice {Tag}"];

        /// <summary>
        /// Internal-only text that must never appear on any supplier page, own included. A return's reason and dispatch
        /// reference are meant for the supplier (SUP-03), like refusal reasons, so they are markers above, not here.
        /// </summary>
        public string[] InternalMarkers => [$"PO note {Tag}", $"GRN note {Tag}", $"Inspection note {Tag}", $"Payment note {Tag}"];
    }

    private async Task<History> HistoryAsync()
    {
        var item = await new SalesTestData(factory, _ct).ItemAsync(price: 900m, stock: 1);
        var tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var userName = $"iso{tag.ToLowerInvariant()}";
        await factory.CreateUserAsync($"st{tag.ToLowerInvariant()}", Roles.InventoryOfficer, u => u.FullName = StaffName);
        var staffId = await factory.QueryAsync(db => db.Users.Where(u => u.UserName == $"st{tag.ToLowerInvariant()}").Select(u => u.Id).SingleAsync(_ct));

        var ids = await factory.QueryAsync(async db =>
        {
            await db.ProductVariants.Where(v => v.Id == item.VariantId).ExecuteUpdateAsync(s => s.SetProperty(v => v.AverageCost, 987.65m), _ct);
            var warehouse = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
            var supplier = new Supplier { SupplierCode = $"SUP-{tag}", SupplierName = $"Supplier {tag}" };
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync(_ct);

            var open = new PurchaseOrder { PoNumber = $"PO-O{tag}", SupplierId = supplier.Id, WarehouseId = warehouse, OrderDate = new DateOnly(2026, 12, 1), Status = PurchaseOrderStatus.Approved, ApprovedAt = DateTime.UtcNow, ApprovedById = staffId, Notes = $"PO note {tag}" };
            open.Lines.Add(new PurchaseOrderLine { VariantId = item.VariantId, QuantityOrdered = 5, UnitCost = 400m });
            var received = new PurchaseOrder { PoNumber = $"PO-R{tag}", SupplierId = supplier.Id, WarehouseId = warehouse, OrderDate = new DateOnly(2026, 12, 1), Status = PurchaseOrderStatus.Received, ApprovedAt = DateTime.UtcNow, ApprovedById = staffId, Notes = $"PO note {tag}" };
            received.Lines.Add(new PurchaseOrderLine { VariantId = item.VariantId, QuantityOrdered = 4, UnitCost = 400m, QuantityReceived = 4, QuantityAccepted = 4 });
            db.PurchaseOrders.AddRange(open, received);
            await db.SaveChangesAsync(_ct);

            var receipt = new GoodsReceipt
            {
                GrnNumber = $"GRN-{tag}", PurchaseOrderId = received.Id, SupplierId = supplier.Id, WarehouseId = warehouse, ReceivedAt = DateTime.UtcNow,
                ReceivedOn = new DateOnly(2026, 12, 2), ReceivedById = staffId, AcceptedTotal = 1600m, PaidAmount = 500m, ReturnedAmount = 400m,
                SupplierInvoiceNumber = $"INV-{tag}", Notes = $"GRN note {tag}",
            };
            receipt.Lines.Add(new GoodsReceiptLine { PurchaseOrderLineId = received.Lines[0].Id, VariantId = item.VariantId, QuantityReceived = 4, QuantityAccepted = 4, UnitCost = 400m, InspectionNotes = $"Inspection note {tag}" });
            db.GoodsReceipts.Add(receipt);
            await db.SaveChangesAsync(_ct);

            var bank = await db.PaymentMethods.Where(m => m.Code == "BANK").Select(m => m.Id).SingleAsync(_ct);
            var payment = new Payment
            {
                PaymentNumber = $"PAY-{tag}", Direction = PaymentDirection.Outbound, PaymentMethodId = bank, TransactionReference = $"TX{tag}", Amount = 500m,
                PaidAt = DateTime.UtcNow, Status = PaymentStatus.Posted, SupplierId = supplier.Id, Notes = $"Payment note {tag}", ReceivedOrPaidById = staffId,
            };
            payment.Allocations.Add(new PaymentAllocation { GoodsReceiptId = receipt.Id, Amount = 500m });
            db.Payments.Add(payment);

            var purchaseReturn = new PurchaseReturn
            {
                ReturnNumber = $"PR-{tag}", GoodsReceiptId = receipt.Id, SupplierId = supplier.Id, WarehouseId = warehouse, Status = PurchaseReturnStatus.Dispatched,
                CreditAmount = 400m, RequestedAt = DateTime.UtcNow, RequestedById = staffId, ApprovedAt = DateTime.UtcNow, ApprovedById = staffId,
                DispatchedAt = DateTime.UtcNow, DispatchReference = $"Courier {tag}", Reason = $"Return reason {tag}",
            };
            purchaseReturn.Lines.Add(new PurchaseReturnLine { GoodsReceiptLineId = receipt.Lines[0].Id, VariantId = item.VariantId, Quantity = 1, UnitCost = 400m });
            db.PurchaseReturns.Add(purchaseReturn);
            await db.SaveChangesAsync(_ct);
            return (supplier.Id, supplier.SupplierName, supplier.SupplierCode, open.Id, open.PoNumber, received.Id, received.PoNumber, receipt.Id);
        });

        await factory.CreateUserAsync(userName, Roles.Supplier, u => u.SupplierId = ids.Item1);
        var userId = await factory.QueryAsync(db => db.Users.Where(u => u.UserName == userName).Select(u => u.Id).SingleAsync(_ct));
        var notificationId = await factory.QueryAsync(async db =>
        {
            var notification = new Notification { UserId = userId, Title = $"Notice {tag}", Message = $"Notice {tag}", CreatedAt = DateTime.UtcNow };
            db.Notifications.Add(notification);
            await db.SaveChangesAsync(_ct);
            return notification.Id;
        });

        return new History(ids.Item1, ids.SupplierName, ids.SupplierCode, ids.Item4, ids.Item5, ids.Item6, ids.Item7, ids.Item8, $"GRN-{tag}",
            $"INV-{tag}", $"PAY-{tag}", $"TX{tag}", $"PR-{tag}", tag, userName, notificationId);
    }

    private async Task<HttpClient> SignInAsync(History history)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(history.UserId, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_suppliers_pages_never_show_another_suppliers_records_or_internal_data()
    {
        var mine = await HistoryAsync();
        var theirs = await HistoryAsync();
        using var portal = await SignInAsync(mine);

        var pages = new[]
        {
            "/Supplier/Dashboard", "/Supplier/Orders", $"/Supplier/Orders?supplierId={Id(theirs.SupplierId)}",
            $"/Supplier/Orders/{Id(mine.OpenOrderId)}", $"/Supplier/Orders/{Id(mine.ReceivedOrderId)}", $"/Supplier/Orders/{Id(mine.ReceivedOrderId)}/print",
            "/Supplier/Account", $"/Supplier/Account?supplierId={Id(theirs.SupplierId)}", $"/Supplier/Account/receipts/{Id(mine.ReceiptId)}",
            $"/Supplier/Account/receipts/{Id(mine.ReceiptId)}/print", "/Notifications", "/Notifications/summary",
        };

        var leaks = new List<string>();
        foreach (var page in pages)
        {
            var response = await portal.GetAsync(new Uri(page, UriKind.Relative), _ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{page}: {(int)response.StatusCode}");
            var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(_ct));
            leaks.AddRange(theirs.Markers.Where(m => html.Contains(m, StringComparison.Ordinal)).Select(m => $"{page} shows the other supplier's '{m}'"));
            leaks.AddRange(mine.InternalMarkers.Concat([StaffName, "987.65", "987.6500"]).Where(m => html.Contains(m, StringComparison.Ordinal)).Select(m => $"{page} shows internal '{m}'"));
        }

        Assert.True(leaks.Count == 0, string.Join('\n', leaks));

        // Searching for the other supplier's order number finds nothing (the search box itself echoes the text typed).
        var search = await portal.GetStringAsync(new Uri($"/Supplier/Orders?q={theirs.OpenPo}", UriKind.Relative), _ct);
        Assert.Contains("No orders match", search, StringComparison.Ordinal);
        Assert.DoesNotContain($"/Supplier/Orders/{Id(theirs.OpenOrderId)}\"", search, StringComparison.Ordinal);

        // The pages do show the supplier's own records, so the scan above looked at real content.
        var account = WebUtility.HtmlDecode(await portal.GetStringAsync(new Uri("/Supplier/Account", UriKind.Relative), _ct));
        Assert.Contains(mine.Grn, account, StringComparison.Ordinal);
        Assert.Contains(mine.Payment, account, StringComparison.Ordinal);
        Assert.Contains(mine.ReturnNumber, account, StringComparison.Ordinal);
        Assert.Contains($"Return reason {mine.Tag}", account, StringComparison.Ordinal); // supplier-facing by design
        Assert.Contains(mine.OpenPo, await portal.GetStringAsync(new Uri("/Supplier/Orders", UriKind.Relative), _ct), StringComparison.Ordinal);
        Assert.Contains($"Notice {mine.Tag}", WebUtility.HtmlDecode(await portal.GetStringAsync(new Uri("/Notifications", UriKind.Relative), _ct)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_suppliers_ids_behave_as_missing_on_every_page()
    {
        var mine = await HistoryAsync();
        var theirs = await HistoryAsync();
        using var portal = await SignInAsync(mine);

        foreach (var page in new[]
        {
            $"/Supplier/Orders/{Id(theirs.OpenOrderId)}", $"/Supplier/Orders/{Id(theirs.ReceivedOrderId)}", $"/Supplier/Orders/{Id(theirs.ReceivedOrderId)}/print",
            $"/Supplier/Account/receipts/{Id(theirs.ReceiptId)}", $"/Supplier/Account/receipts/{Id(theirs.ReceiptId)}/print",
        })
        {
            Assert.True((await portal.GetAsync(new Uri(page, UriKind.Relative), _ct)).StatusCode == HttpStatusCode.NotFound, page);
        }
    }

    [Fact]
    public async Task A_supplier_cannot_answer_another_suppliers_order_or_touch_their_notifications()
    {
        var mine = await HistoryAsync();
        var theirs = await HistoryAsync();
        using var portal = await SignInAsync(mine);
        var version = await factory.QueryAsync(db => db.PurchaseOrders.Where(p => p.Id == theirs.OpenOrderId).Select(p => p.Version).SingleAsync(_ct));
        var form = $"/Supplier/Orders/{Id(mine.OpenOrderId)}"; // a page of their own that carries the antiforgery token

        var confirm = await portal.SubmitAsync(form, $"/Supplier/Orders/{Id(theirs.OpenOrderId)}/confirm", new Dictionary<string, string> { ["version"] = version.ToString() });
        var decline = await portal.SubmitAsync(form, $"/Supplier/Orders/{Id(theirs.OpenOrderId)}/decline", new Dictionary<string, string> { ["version"] = version.ToString(), ["reason"] = "Not ours" });
        var open = await portal.SubmitAsync("/Notifications", $"/Notifications/{theirs.NotificationId}/open", new Dictionary<string, string>());
        var read = await portal.SubmitAsync("/Notifications", $"/Notifications/{theirs.NotificationId}/read", new Dictionary<string, string>());

        Assert.Equal(HttpStatusCode.NotFound, confirm.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, decline.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, open.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        var order = await factory.QueryAsync(db => db.PurchaseOrders.AsNoTracking().SingleAsync(p => p.Id == theirs.OpenOrderId, _ct));
        Assert.Equal((PurchaseOrderStatus.Approved, (DateTime?)null, version), (order.Status, order.SupplierRespondedAt, order.Version));
        Assert.False(await factory.QueryAsync(db => db.Notifications.Where(n => n.Id == theirs.NotificationId).Select(n => n.IsRead).SingleAsync(_ct)));

        await portal.SubmitAsync("/Notifications", "/Notifications/read-all", new Dictionary<string, string>());
        Assert.False(await factory.QueryAsync(db => db.Notifications.Where(n => n.Id == theirs.NotificationId).Select(n => n.IsRead).SingleAsync(_ct)));
        Assert.True(await factory.QueryAsync(db => db.Notifications.Where(n => n.Id == mine.NotificationId).Select(n => n.IsRead).SingleAsync(_ct)));
    }

    [Fact]
    public async Task Removing_or_switching_off_a_supplier_locks_its_portal_logins_out()
    {
        var history = await HistoryAsync();
        using var portal = await SignInAsync(history);
        await factory.QueryAsync(db => db.Suppliers.Where(s => s.Id == history.SupplierId).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false), _ct));

        using var again = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var signIn = await again.SignInAsync(history.UserId, SqliteWebApplicationFactory.Password);

        Assert.NotEqual(HttpStatusCode.Redirect, signIn.StatusCode);
    }
}
