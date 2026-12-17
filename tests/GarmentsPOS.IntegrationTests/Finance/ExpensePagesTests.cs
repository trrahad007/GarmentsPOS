using System.Net;
using System.Text.RegularExpressions;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Finance;

/// <summary>Expenses through HTTP (FIN-04): record, void, categories, access.</summary>
public sealed partial class ExpensePagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private Task<string> GetAsync(HttpClient client, string path) => client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"ex{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);
        return client;
    }

    [Fact]
    public async Task A_manager_records_and_voids_an_expense_and_an_admin_can_only_read_it()
    {
        var (category, method) = await factory.QueryAsync(async db => (
            await db.ExpenseCategories.Where(c => c.Name == "Electricity and utilities").Select(c => c.Id).SingleAsync(_ct),
            await db.PaymentMethods.Where(m => m.Code == "BANK").Select(m => m.Id).SingleAsync(_ct)));
        const string form = "/Finance/Expenses/new";
        string path;

        using (var manager = await SignedInAsync(Roles.Manager))
        {
            var page = await GetAsync(manager, form);
            Assert.Contains("no register open", page, StringComparison.Ordinal);
            Assert.DoesNotContain(" style=\"", page, StringComparison.OrdinalIgnoreCase);

            var refused = await manager.SubmitAsync(form, form, new Dictionary<string, string>
            {
                ["ExpenseCategoryId"] = $"{category}", ["Amount"] = "4200", ["Description"] = "DESCO bill", ["PaymentMethodId"] = $"{method}",
            });
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            Assert.Contains("reference", await refused.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);

            var created = await manager.SubmitAsync(form, form, new Dictionary<string, string>
            {
                ["ExpenseCategoryId"] = $"{category}", ["Amount"] = "4200", ["Description"] = "DESCO bill, November",
                ["PaymentMethodId"] = $"{method}", ["Reference"] = "DBBL-55102",
            });
            path = created.Headers.Location!.OriginalString;
            Assert.Matches("^/Finance/Expenses/[0-9]+$", path);
            Assert.Contains("DESCO bill, November", await GetAsync(manager, "/Finance/Expenses"), StringComparison.Ordinal);

            var details = await GetAsync(manager, path);
            var voided = await manager.SubmitAsync(path, $"{path}/void", new Dictionary<string, string>
            {
                ["version"] = VersionPattern().Match(details).Groups[1].Value, ["reason"] = "Entered on the wrong day",
            });
            Assert.Equal(path, voided.Headers.Location?.OriginalString);
            Assert.Contains("Entered on the wrong day", WebUtility.HtmlDecode(await GetAsync(manager, path)), StringComparison.Ordinal);
        }

        var id = int.Parse(path[(path.LastIndexOf('/') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(ExpenseStatus.Voided, await factory.QueryAsync(db => db.Expenses.Where(e => e.Id == id).Select(e => e.Status).SingleAsync(_ct)));

        using var admin = await SignedInAsync(Roles.Admin);
        var list = await GetAsync(admin, "/Finance/Expenses");
        Assert.Contains("DESCO bill, November", list, StringComparison.Ordinal);
        Assert.DoesNotContain("Record expense", list, StringComparison.Ordinal);
        var denied = await admin.GetAsync(new Uri(form, UriKind.Relative), _ct);
        Assert.StartsWith("http://localhost/Account/AccessDenied", denied.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_manager_adds_and_switches_off_a_category()
    {
        using var manager = await SignedInAsync(Roles.Manager);
        const string path = "/Finance/Expenses/categories";
        var name = $"Internet {Guid.NewGuid():N}"[..14];

        var added = await manager.SubmitAsync(path, path, new Dictionary<string, string> { ["name"] = name });
        Assert.Equal(path, added.Headers.Location?.OriginalString);
        var id = await factory.QueryAsync(db => db.ExpenseCategories.Where(c => c.Name == name).Select(c => c.Id).SingleAsync(_ct));

        var off = await manager.SubmitAsync(path, path, new Dictionary<string, string> { ["id"] = $"{id}", ["name"] = name, ["isActive"] = "false" });
        Assert.Equal(path, off.Headers.Location?.OriginalString);
        Assert.False(await factory.QueryAsync(db => db.ExpenseCategories.Where(c => c.Id == id).Select(c => c.IsActive).SingleAsync(_ct)));
    }

    [Fact]
    public async Task Inventory_and_sales_staff_cannot_reach_expenses()
    {
        foreach (var role in new[] { Roles.InventoryOfficer, Roles.SalesEmployee })
        {
            using var client = await SignedInAsync(role);
            var response = await client.GetAsync(new Uri("/Finance/Expenses", UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }

    [GeneratedRegex("name=\"version\" value=\"([^\"]+)\"")]
    private static partial Regex VersionPattern();
}
