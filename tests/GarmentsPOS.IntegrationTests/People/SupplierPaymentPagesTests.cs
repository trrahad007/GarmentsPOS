using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.People;

/// <summary>Supplier payables through HTTP (FIN-03): account panel, paying, voucher, statement, access.</summary>
public sealed class SupplierPaymentPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private Task<string> GetAsync(HttpClient client, string path) => client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);

    private static string Text(string html) => WebUtility.HtmlDecode(html);

    private Task<(int SupplierId, int ReceiptId, string Grn)> OwedAsync(decimal accepted) => factory.QueryAsync(async db =>
    {
        var code = Guid.NewGuid().ToString("N")[..6];
        var supplier = new Supplier { SupplierCode = "SUP-" + code, SupplierName = "Payable Supplier " + code };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync(_ct);
        var main = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        var order = new PurchaseOrder { PoNumber = "PO-T-" + code, SupplierId = supplier.Id, WarehouseId = main, OrderDate = new DateOnly(2026, 12, 15), Status = PurchaseOrderStatus.Received, ApprovedAt = DateTime.UtcNow };
        db.PurchaseOrders.Add(order);
        await db.SaveChangesAsync(_ct);
        var receipt = new GoodsReceipt
        {
            GrnNumber = "GRN-T-" + code, PurchaseOrderId = order.Id, SupplierId = supplier.Id, WarehouseId = main,
            ReceivedAt = DateTime.UtcNow, ReceivedOn = new DateOnly(2026, 12, 15), AcceptedTotal = accepted, SupplierInvoiceNumber = "INV-" + code,
        };
        db.GoodsReceipts.Add(receipt);
        await db.SaveChangesAsync(_ct);
        return (supplier.Id, receipt.Id, receipt.GrnNumber);
    });

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"pay{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);
        return client;
    }

    [Fact]
    public async Task A_manager_pays_a_supplier_prints_the_voucher_and_sees_the_statement()
    {
        var (supplierId, receiptId, grn) = await OwedAsync(12_000m);
        using var client = await SignedInAsync(Roles.Manager);

        Assert.Contains($"/People/Suppliers/{supplierId}/pay?receipt={receiptId}", await GetAsync(client, $"/Purchasing/Receipts/{receiptId}"), StringComparison.Ordinal);
        var details = Text(await GetAsync(client, $"/People/Suppliers/{supplierId}"));
        Assert.Contains("৳12,000.00", details, StringComparison.Ordinal);
        Assert.Contains("Pay supplier", details, StringComparison.Ordinal);
        Assert.Contains($"href=\"/People/Suppliers/{supplierId}\"", await GetAsync(client, "/People/Suppliers?owed=true"), StringComparison.Ordinal);

        var path = $"/People/Suppliers/{supplierId}/pay";
        var bank = await factory.QueryAsync(db => db.PaymentMethods.Where(m => m.Code == "BANK").Select(m => m.Id).SingleAsync(_ct));
        var fields = new Dictionary<string, string> { ["Pay.PaymentMethodId"] = bank.ToString(CultureInfo.InvariantCulture), ["Pay.Amount"] = "5000" };
        var noReference = await client.SubmitAsync(path, path, fields);
        Assert.Equal(HttpStatusCode.OK, noReference.StatusCode);
        Assert.Contains("reference", Text(await noReference.Content.ReadAsStringAsync(_ct)), StringComparison.OrdinalIgnoreCase);

        fields["Pay.Reference"] = "CHQ-" + supplierId;
        var paid = await client.SubmitAsync(path, path, fields);
        var location = paid.Headers.Location?.OriginalString ?? "";
        Assert.StartsWith($"/People/Suppliers/{supplierId}?paid=", location, StringComparison.Ordinal);
        var paymentId = location[(location.IndexOf('=', StringComparison.Ordinal) + 1)..];

        var after = Text(await GetAsync(client, location));
        Assert.Contains("Print payment voucher", after, StringComparison.Ordinal);
        Assert.Contains("৳7,000.00", after, StringComparison.Ordinal);

        var voucher = Text(await GetAsync(client, $"/People/Suppliers/{supplierId}/vouchers/{paymentId}?auto=true"));
        Assert.Contains("Payment voucher", voucher, StringComparison.Ordinal);
        Assert.Contains(grn, voucher, StringComparison.Ordinal);
        Assert.Contains("gp-print-page--autoprint", voucher, StringComparison.Ordinal);
        Assert.DoesNotContain(" style=\"", voucher, StringComparison.OrdinalIgnoreCase);
        var (otherSupplier, _, _) = await OwedAsync(100m);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri($"/People/Suppliers/{otherSupplier}/vouchers/{paymentId}", UriKind.Relative), _ct)).StatusCode);

        Assert.Matches(new Regex("Closing balance.*?৳7,000\\.00", RegexOptions.Singleline), Text(await GetAsync(client, $"/People/Suppliers/{supplierId}/statement")));
    }

    [Fact]
    public async Task Inventory_officers_see_suppliers_but_not_what_is_owed_and_cannot_pay()
    {
        var (supplierId, receiptId, _) = await OwedAsync(3_000m);
        using var client = await SignedInAsync(Roles.InventoryOfficer);

        var details = Text(await GetAsync(client, $"/People/Suppliers/{supplierId}"));
        Assert.DoesNotContain("We owe", details, StringComparison.Ordinal);
        Assert.DoesNotContain("৳3,000.00 still owed", Text(await GetAsync(client, $"/Purchasing/Receipts/{receiptId}")), StringComparison.Ordinal);
        foreach (var path in new[] { $"/People/Suppliers/{supplierId}/pay", $"/People/Suppliers/{supplierId}/statement" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }
}
