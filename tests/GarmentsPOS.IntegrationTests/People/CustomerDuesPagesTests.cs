using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using GarmentsPOS.Application.Common.Validation;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.People;

/// <summary>Customer dues through HTTP (FIN-02): account panel, collecting, money receipt, statement, access.</summary>
public sealed class CustomerDuesPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private SalesTestData Data => new(factory, _ct);

    private Task<string> GetAsync(HttpClient client, string path) => client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);

    private static string Text(string html) => WebUtility.HtmlDecode(html);

    private Task<int> CustomerAsync() => factory.QueryAsync(async db =>
    {
        var phone = "017" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        var customer = new Customer { CustomerCode = "CUS-" + phone[^6..], FullName = "Due Customer " + phone[^4..], Phone = phone, PhoneKey = ContactFormat.PhoneKey(phone), CreditLimit = 10_000m };
        db.Customers.Add(customer);
        await db.SaveChangesAsync(_ct);
        return customer.Id;
    });

    [Fact]
    public async Task A_cashier_collects_a_due_prints_the_receipt_and_sees_the_statement()
    {
        var item = await Data.ItemAsync(price: 700m, stock: 5);
        var customer = await CustomerAsync();
        var (client, _) = await Data.CashierAsync(openRegister: true);
        using (client)
        {
            var (saleId, invoice) = await Data.SellAsync(client, item.VariantId, 2, cash: 0m, customerId: customer); // ৳1,400 on credit

            Assert.Contains($"/People/Customers/{customer}/dues?sale={saleId}", await GetAsync(client, $"/Sales/Invoices/{saleId}"), StringComparison.Ordinal);
            var details = Text(await GetAsync(client, $"/People/Customers/{customer}"));
            Assert.Contains("৳1,400.00", details, StringComparison.Ordinal);
            Assert.Contains("Collect payment", details, StringComparison.Ordinal);
            Assert.Contains($"href=\"/People/Customers/{customer}\"", await GetAsync(client, "/People/Customers?due=true"), StringComparison.Ordinal);

            var path = $"/People/Customers/{customer}/dues";
            var cash = await Data.CashAsync();
            var tooMuch = await client.SubmitAsync(path, path, new Dictionary<string, string>
            {
                ["Collect.PaymentMethodId"] = cash.ToString(CultureInfo.InvariantCulture), ["Collect.Amount"] = "1500",
            });
            Assert.Equal(HttpStatusCode.OK, tooMuch.StatusCode);
            Assert.Contains("Only ৳1,400.00 is due", Text(await tooMuch.Content.ReadAsStringAsync(_ct)), StringComparison.Ordinal);

            var collected = await client.SubmitAsync(path, path, new Dictionary<string, string>
            {
                ["Collect.PaymentMethodId"] = cash.ToString(CultureInfo.InvariantCulture), ["Collect.Amount"] = "1000",
            });
            var location = collected.Headers.Location?.OriginalString ?? "";
            Assert.StartsWith($"/People/Customers/{customer}?received=", location, StringComparison.Ordinal);
            var paymentId = location[(location.IndexOf('=', StringComparison.Ordinal) + 1)..];

            var after = Text(await GetAsync(client, location));
            Assert.Contains("Print money receipt", after, StringComparison.Ordinal);
            Assert.Contains("৳400.00", after, StringComparison.Ordinal);

            var receipt = Text(await GetAsync(client, $"/People/Customers/{customer}/receipts/{paymentId}?auto=true"));
            Assert.Contains("Money receipt", receipt, StringComparison.Ordinal);
            Assert.Contains("gp-print-page--autoprint", receipt, StringComparison.Ordinal);
            Assert.Contains(invoice, receipt, StringComparison.Ordinal);
            Assert.DoesNotContain(" style=\"", receipt, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri($"/People/Customers/{await CustomerAsync()}/receipts/{paymentId}", UriKind.Relative), _ct)).StatusCode);

            var statement = Text(await GetAsync(client, $"/People/Customers/{customer}/statement"));
            Assert.Contains(invoice, statement, StringComparison.Ordinal);
            Assert.Matches(new Regex("Closing balance.*?৳400\\.00", RegexOptions.Singleline), statement);
        }
    }

    [Fact]
    public async Task Staff_without_dues_collection_cannot_open_the_collect_page()
    {
        var customer = await CustomerAsync();
        var userName = $"due{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.InventoryOfficer);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

        var response = await client.GetAsync(new Uri($"/People/Customers/{customer}/dues", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, await factory.QueryAsync(db => db.Payments.CountAsync(p => p.CustomerId == customer, _ct)));
    }
}
