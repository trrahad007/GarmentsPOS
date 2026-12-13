using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.People;

public sealed class SupplierPageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_manager_adds_edits_and_deactivates_a_supplier()
    {
        using var client = await SignedInAsync(Roles.Manager);
        var name = "Supplier " + Guid.NewGuid().ToString("N")[..6];

        var create = await client.SubmitAsync("/People/Suppliers/new", "/People/Suppliers/new", new Dictionary<string, string>
        {
            ["Name"] = name,
            ["ContactPerson"] = "Rafiq Ahmed",
            ["Phone"] = "01712-345678",
            ["Email"] = "orders@example.com",
            ["PaymentTermsDays"] = "15",
            ["IsActive"] = "true",
        });
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        var supplier = await factory.QueryAsync(db => db.Suppliers.AsNoTracking().SingleAsync(s => s.SupplierName == name, _ct));
        Assert.StartsWith("SUP-", supplier.SupplierCode, StringComparison.Ordinal);
        Assert.Equal(15, supplier.PaymentTermsDays);

        var editPath = $"/People/Suppliers/{supplier.Id}/edit";
        var edit = await client.SubmitAsync(editPath, editPath, new Dictionary<string, string>
        {
            ["Code"] = "HACKED-1", // ignored: codes are fixed
            ["Name"] = name,
            ["PaymentTermsDays"] = "45",
            ["IsActive"] = "true",
        });
        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);

        var details = $"/People/Suppliers/{supplier.Id}";
        Assert.Equal(HttpStatusCode.Redirect, (await client.SubmitAsync(details, $"{details}/deactivate", new Dictionary<string, string>())).StatusCode);

        var saved = await factory.QueryAsync(db => db.Suppliers.AsNoTracking().SingleAsync(s => s.Id == supplier.Id, _ct));
        Assert.Equal((supplier.SupplierCode, 45, false), (saved.SupplierCode, saved.PaymentTermsDays, saved.IsActive));
        var page = await client.GetStringAsync(new Uri(details, UriKind.Relative), _ct);
        Assert.Contains("Supplier deactivated. Its portal logins are locked out.", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Invalid_input_is_shown_on_the_form()
    {
        using var client = await SignedInAsync(Roles.Admin);

        var response = await client.SubmitAsync("/People/Suppliers/new", "/People/Suppliers/new", new Dictionary<string, string>
        {
            ["Name"] = "Bad email supplier",
            ["Email"] = "not-an-email",
            ["PaymentTermsDays"] = "30",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Enter a valid email address", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Inventory_officers_can_view_suppliers_but_not_change_them()
    {
        var id = await SupplierAsync();
        using var client = await SignedInAsync(Roles.InventoryOfficer);

        var list = await client.GetStringAsync(new Uri("/People/Suppliers", UriKind.Relative), _ct);
        Assert.DoesNotContain("Add supplier", list, StringComparison.Ordinal);
        var details = await client.GetStringAsync(new Uri($"/People/Suppliers/{id}", UriKind.Relative), _ct);
        Assert.DoesNotContain(">Deactivate<", details, StringComparison.Ordinal);

        var edit = await client.GetAsync(new Uri($"/People/Suppliers/{id}/edit", UriKind.Relative), _ct);
        Assert.StartsWith("http://localhost/Account/AccessDenied", edit.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Roles.SalesEmployee)]
    [InlineData(Roles.Supplier)]
    public async Task Sales_staff_and_suppliers_cannot_see_the_supplier_list(string role)
    {
        using var client = await SignedInAsync(role);

        var response = await client.GetAsync(new Uri("/People/Suppliers", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_portal_user_of_a_deactivated_supplier_cannot_sign_in()
    {
        var id = await SupplierAsync();
        var userName = $"por{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.Supplier, u => u.SupplierId = id);
        await factory.QueryAsync(async db =>
        {
            await db.Suppliers.Where(s => s.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false), _ct);
            return 0;
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode); // back on the form, not signed in
        Assert.Contains("deactivated", await response.Content.ReadAsStringAsync(_ct), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Supplier_pages_contain_no_inline_code_blocked_by_the_CSP()
    {
        var id = await SupplierAsync();
        using var client = await SignedInAsync(Roles.Manager);

        foreach (var path in new[] { "/People/Suppliers", "/People/Suppliers/new", $"/People/Suppliers/{id}", $"/People/Suppliers/{id}/edit" })
        {
            var html = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    [Fact]
    public async Task An_unknown_supplier_returns_404()
    {
        using var client = await SignedInAsync(Roles.Manager);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/People/Suppliers/987654", UriKind.Relative), _ct)).StatusCode);
    }

    private Task<int> SupplierAsync() => factory.QueryAsync(async db =>
    {
        var code = "T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var supplier = new Supplier { SupplierCode = code, SupplierName = "Test supplier " + code, Phone = "01700000000" };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync(_ct);
        return supplier.Id;
    });

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"sup{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }
}
