using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GarmentsPOS.IntegrationTests.Sales;

/// <summary>Invoice history and printable invoices (POS-05) through HTTP: own vs all sales, print pages, access.</summary>
public sealed class InvoicePagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private SalesTestData Data => new(factory, _ct);

    private Task<string> GetAsync(HttpClient client, string path) => client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);

    private static string Text(string html) => WebUtility.HtmlDecode(html);

    [Fact]
    public async Task A_cashier_finds_their_invoice_and_prints_it_on_a_receipt_or_A4()
    {
        var item = await Data.ItemAsync(price: 650m, stock: 5);
        var (client, _) = await Data.CashierAsync(openRegister: true);
        using (client)
        {
            var (saleId, invoice) = await Data.SellAsync(client, item.VariantId, 2, cash: 1500m);

            var list = Text(await GetAsync(client, "/Sales/Invoices"));
            Assert.Contains(invoice, list, StringComparison.Ordinal);
            Assert.Contains("The sales you made", list, StringComparison.Ordinal);
            Assert.DoesNotContain("Sold by", list, StringComparison.Ordinal);

            var details = Text(await GetAsync(client, $"/Sales/Invoices/{saleId}"));
            Assert.Contains("৳1,300.00", details, StringComparison.Ordinal);
            Assert.Contains("change given ৳200.00", details, StringComparison.Ordinal);
            Assert.Contains($"/Sales/Invoices/{saleId}/print?paper=Receipt", details, StringComparison.Ordinal);

            var receipt = await GetAsync(client, $"/Sales/Invoices/{saleId}/print?paper=Receipt&auto=true");
            Assert.Contains("gp-invoice--receipt", receipt, StringComparison.Ordinal);
            Assert.Contains("gp-print-page--autoprint", receipt, StringComparison.Ordinal);
            Assert.Contains(invoice, receipt, StringComparison.Ordinal);
            Assert.Contains("৳1,500.00", Text(receipt), StringComparison.Ordinal); // cash handed over
            Assert.Contains("৳200.00", Text(receipt), StringComparison.Ordinal);   // change
            Assert.DoesNotContain(" style=\"", receipt, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", receipt);

            var a4 = await GetAsync(client, $"/Sales/Invoices/{saleId}/print?paper=A4");
            Assert.Contains("gp-invoice--a4", a4, StringComparison.Ordinal);
            Assert.DoesNotContain("gp-print-page--autoprint", a4, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Another_cashiers_invoice_is_not_found_but_a_manager_sees_every_sale()
    {
        var item = await Data.ItemAsync(price: 300m, stock: 5);
        var (seller, _) = await Data.CashierAsync(openRegister: true);
        var (other, _) = await Data.CashierAsync(openRegister: false);
        using (seller)
        using (other)
        {
            var (saleId, invoice) = await Data.SellAsync(seller, item.VariantId, 1, cash: 300m);

            Assert.DoesNotContain(invoice, await GetAsync(other, "/Sales/Invoices"), StringComparison.Ordinal);
            foreach (var path in new[] { $"/Sales/Invoices/{saleId}", $"/Sales/Invoices/{saleId}/print" })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(new Uri(path, UriKind.Relative), _ct)).StatusCode);
            }

            foreach (var role in new[] { Roles.Manager, Roles.Admin })
            {
                var userName = $"inv{Guid.NewGuid():N}"[..12];
                await factory.CreateUserAsync(userName, role);
                using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
                await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

                var list = await GetAsync(client, $"/Sales/Invoices?q={invoice}");
                Assert.Contains(invoice, list, StringComparison.Ordinal);
                Assert.Contains("Sold by", list, StringComparison.Ordinal);
                Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri($"/Sales/Invoices/{saleId}/print", UriKind.Relative), _ct)).StatusCode);
            }
        }
    }

    [Fact]
    public async Task A_manager_cancels_a_sale_from_the_invoice_page_and_salespeople_cannot()
    {
        var item = await Data.ItemAsync(price: 400m, stock: 5);
        var (seller, _) = await Data.CashierAsync(openRegister: true);
        var (manager, _) = await Data.CashierAsync(openRegister: true, Roles.Manager);
        using (seller)
        using (manager)
        {
            var (saleId, invoice) = await Data.SellAsync(seller, item.VariantId, 2, cash: 800m);
            var path = $"/Sales/Invoices/{saleId}";

            Assert.DoesNotContain("Cancel this sale", await GetAsync(seller, path), StringComparison.Ordinal);
            var refused = await seller.SubmitAsync(path, $"{path}/cancel", new Dictionary<string, string> { ["Cancel.Reason"] = "Try" });
            Assert.StartsWith("http://localhost/Account/AccessDenied", refused.Headers.Location?.ToString(), StringComparison.Ordinal);

            var page = Text(await GetAsync(manager, path));
            Assert.Contains("৳800.00 by Cash from Till ", page, StringComparison.Ordinal); // the register that took the sale
            var version = System.Text.RegularExpressions.Regex.Match(page, "name=\"Cancel.Version\" value=\"([^\"]+)\"").Groups[1].Value;

            var missingReason = await manager.SubmitAsync(path, $"{path}/cancel", new Dictionary<string, string> { ["Cancel.Version"] = version });
            Assert.Equal(HttpStatusCode.OK, missingReason.StatusCode);
            Assert.Contains("Say why the sale is being cancelled", Text(await missingReason.Content.ReadAsStringAsync(_ct)), StringComparison.Ordinal);

            var cancelled = await manager.SubmitAsync(path, $"{path}/cancel", new Dictionary<string, string>
            {
                ["Cancel.Version"] = version, ["Cancel.Reason"] = "Rang up the wrong size",
            });
            Assert.Equal(path, cancelled.Headers.Location?.OriginalString);
            var after = Text(await GetAsync(manager, path));
            Assert.Contains("Cancelled and ৳800.00 refunded", after, StringComparison.Ordinal);
            Assert.Contains("Rang up the wrong size", after, StringComparison.Ordinal);
            Assert.DoesNotContain("Cancel this sale", after, StringComparison.Ordinal);
            Assert.Equal(5, await factory.QueryAsync(db => Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
                db.StockBalances.Where(b => b.VariantId == item.VariantId).Select(b => b.QuantityOnHand), _ct)));
            Assert.Contains("Cancelled: not a valid invoice", await GetAsync(manager, $"{path}/print"), StringComparison.Ordinal);
            Assert.Contains(invoice, await GetAsync(manager, "/Sales/Invoices?status=Cancelled"), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(Roles.InventoryOfficer)]
    public async Task Staff_without_sales_access_cannot_open_invoices(string role)
    {
        var userName = $"inv{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

        foreach (var path in new[] { "/Sales/Invoices", "/Sales/Invoices/1", "/Sales/Invoices/1/print" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }
}
