using System.Net;
using System.Text.Json;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.People;

/// <summary>Customer pages (PPL-02): who may see and change customers, and the credit-limit rule end to end.</summary>
public sealed class CustomerPageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_salesperson_adds_a_customer_without_a_credit_limit()
    {
        using var client = await StaffAsync(Roles.SalesEmployee);
        var form = await client.GetStringAsync(new Uri("/People/Customers/new", UriKind.Relative), _ct);
        Assert.Contains("Only a manager can change the credit limit.", form, StringComparison.Ordinal);
        var phone = UniquePhone();

        var response = await client.SubmitAsync("/People/Customers/new", "/People/Customers/new", new Dictionary<string, string>
        {
            ["Name"] = "Ayesha Siddiqua", ["Phone"] = phone, ["CreditLimit"] = "0", ["IsActive"] = "true",
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var stored = await factory.QueryAsync(db => db.Customers.AsNoTracking().SingleAsync(c => c.Phone == phone, _ct));
        Assert.Equal(("Ayesha Siddiqua", 0m), (stored.FullName, stored.CreditLimit));
    }

    [Fact]
    public async Task A_salesperson_posting_a_credit_limit_is_refused_by_the_server()
    {
        using var client = await StaffAsync(Roles.SalesEmployee);
        var phone = UniquePhone();

        var response = await client.SubmitAsync("/People/Customers/new", "/People/Customers/new", new Dictionary<string, string>
        {
            ["Name"] = "Sneaky Credit", ["Phone"] = phone, ["CreditLimit"] = "50000", ["IsActive"] = "true",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Only a manager can change", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(_ct)), StringComparison.Ordinal);
        Assert.False(await factory.QueryAsync(db => db.Customers.AnyAsync(c => c.Phone == phone, _ct)));
    }

    [Fact]
    public async Task A_manager_sets_a_credit_limit()
    {
        var id = await CustomerAsync();
        using var client = await StaffAsync(Roles.Manager);

        var response = await client.SubmitAsync($"/People/Customers/{id}/edit", $"/People/Customers/{id}/edit", new Dictionary<string, string>
        {
            ["Name"] = "Regular Customer", ["CreditLimit"] = "15000", ["IsActive"] = "true",
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(15000m, await factory.QueryAsync(db => db.Customers.Where(c => c.Id == id).Select(c => c.CreditLimit).SingleAsync(_ct)));
        Assert.Contains("৳15,000.00", WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/People/Customers/{id}", UriKind.Relative), _ct)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_lookup_finds_a_customer_by_phone_in_any_format()
    {
        var phone = UniquePhone();
        var id = await CustomerAsync(phone);
        using var client = await StaffAsync(Roles.SalesEmployee);

        var json = await client.GetStringAsync(new Uri($"/People/Customers/lookup?q={Uri.EscapeDataString("+880 " + phone[1..])}", UriKind.Relative), _ct);

        using var doc = JsonDocument.Parse(json);
        Assert.Equal(id, doc.RootElement[0].GetProperty("id").GetInt32());
    }

    [Theory]
    [InlineData(Roles.InventoryOfficer)]
    [InlineData(Roles.Supplier)]
    public async Task Roles_without_customer_access_are_refused(string role)
    {
        using var client = await StaffAsync(role);

        foreach (var path in new[] { "/People/Customers", "/People/Customers/lookup?q=ayesha", "/People/Customers/new" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Salespeople_see_customers_but_not_suppliers()
    {
        using var client = await StaffAsync(Roles.SalesEmployee);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/People/Customers", UriKind.Relative), _ct)).StatusCode);
        var suppliers = await client.GetAsync(new Uri("/People/Suppliers", UriKind.Relative), _ct);
        Assert.StartsWith("http://localhost/Account/AccessDenied", suppliers.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Customer_pages_contain_no_inline_code()
    {
        var id = await CustomerAsync();
        using var client = await StaffAsync(Roles.Manager);

        foreach (var path in new[] { "/People/Customers", $"/People/Customers/{id}", "/People/Customers/new", $"/People/Customers/{id}/edit" })
        {
            var html = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    private static string UniquePhone() => "017" + Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private Task<int> CustomerAsync(string? phone = null) => factory.QueryAsync(async db =>
    {
        var code = "CUS-T" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var customer = new Customer { CustomerCode = code, FullName = "Regular Customer", Phone = phone, PhoneKey = GarmentsPOS.Application.Common.Validation.ContactFormat.PhoneKey(phone) };
        db.Customers.Add(customer);
        await db.SaveChangesAsync(_ct);
        return customer.Id;
    });

    private async Task<HttpClient> StaffAsync(string role)
    {
        var userName = $"cus{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role, role == Roles.Supplier ? u => u.SupplierId = null : null);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }
}
