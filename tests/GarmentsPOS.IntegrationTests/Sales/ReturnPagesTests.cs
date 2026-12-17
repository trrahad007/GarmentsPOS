using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Sales;

/// <summary>Sales returns through HTTP (RET-01): find the invoice, return an item, slip, invoice panel, access.</summary>
public sealed partial class ReturnPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private SalesTestData Data => new(factory, _ct);

    private Task<string> GetAsync(HttpClient client, string path) => client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);

    [Fact]
    public async Task A_cashier_finds_the_invoice_returns_an_item_and_prints_the_slip()
    {
        var item = await Data.ItemAsync(price: 600m, stock: 5);
        var (client, _) = await Data.CashierAsync(openRegister: true);
        using (client)
        {
            var (saleId, invoice) = await Data.SellAsync(client, item.VariantId, 2, cash: 1200m);

            var found = await client.GetAsync(new Uri($"/Sales/Returns?invoice={invoice.ToLowerInvariant()}", UriKind.Relative), _ct);
            Assert.Equal($"/Sales/Returns/new?sale={saleId}", found.Headers.Location?.OriginalString);
            Assert.Contains("No invoice numbered INV-0000", WebUtility.HtmlDecode(await GetAsync(client, "/Sales/Returns?invoice=INV-0000")), StringComparison.Ordinal);

            var form = await GetAsync(client, $"/Sales/Returns/new?sale={saleId}");
            var saleLineId = LineIdPattern().Match(form).Groups[1].Value;
            var cash = (await Data.CashAsync()).ToString(CultureInfo.InvariantCulture);
            var fields = new Dictionary<string, string>
            {
                ["Return.Lines[0].SaleLineId"] = saleLineId, ["Return.Lines[0].Quantity"] = "3", ["Return.Lines[0].Condition"] = "Resellable",
                ["Return.Reason"] = "Too small", ["Return.RefundPaymentMethodId"] = cash,
            };
            var tooMany = await client.SubmitAsync($"/Sales/Returns/new?sale={saleId}", $"/Sales/Returns/new?sale={saleId}", fields);
            Assert.Equal(HttpStatusCode.OK, tooMany.StatusCode);
            Assert.Contains("Only 2 of one item", WebUtility.HtmlDecode(await tooMany.Content.ReadAsStringAsync(_ct)), StringComparison.Ordinal);

            fields["Return.Lines[0].Quantity"] = "1";
            var created = await client.SubmitAsync($"/Sales/Returns/new?sale={saleId}", $"/Sales/Returns/new?sale={saleId}", fields);
            var location = created.Headers.Location?.OriginalString ?? "";
            Assert.StartsWith("/Sales/Returns/", location, StringComparison.Ordinal);

            var details = WebUtility.HtmlDecode(await GetAsync(client, location));
            Assert.Contains("Completed", details, StringComparison.Ordinal);
            Assert.Contains("৳600.00", details, StringComparison.Ordinal);
            Assert.Equal(4, await factory.QueryAsync(db => db.StockBalances.Where(b => b.VariantId == item.VariantId).Select(b => b.QuantityOnHand).SingleAsync(_ct)));

            var slip = await GetAsync(client, $"{location}/print?auto=true");
            Assert.Contains("Return slip", slip, StringComparison.Ordinal);
            Assert.Contains("gp-print-page--autoprint", slip, StringComparison.Ordinal);
            Assert.DoesNotContain(" style=\"", slip, StringComparison.OrdinalIgnoreCase);

            var invoicePage = await GetAsync(client, $"/Sales/Invoices/{saleId}");
            Assert.Contains(location, invoicePage, StringComparison.Ordinal);
            Assert.Contains("1 returned", invoicePage, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Inventory_officers_cannot_reach_returns()
    {
        var userName = $"ret{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.InventoryOfficer);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

        foreach (var path in new[] { "/Sales/Returns", "/Sales/Returns/new?sale=1", "/Sales/Returns/1" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }

    [GeneratedRegex("name=\"Return.Lines\\[0\\].SaleLineId\" value=\"(\\d+)\"")]
    private static partial Regex LineIdPattern();
}
