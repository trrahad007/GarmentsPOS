using System.Net;
using System.Text.RegularExpressions;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Inventory;

/// <summary>Stock adjustments through HTTP (INV-05): an officer requests, a manager approves, access.</summary>
public sealed partial class StockAdjustmentPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private Task<string> GetAsync(HttpClient client, string path) => client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"adj{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);
        return client;
    }

    private Task<int> OnHandAsync(int variantId) =>
        factory.QueryAsync(db => db.StockBalances.Where(b => b.VariantId == variantId).Select(b => b.QuantityOnHand).SingleAsync(_ct));

    [Fact]
    public async Task An_officer_requests_and_a_manager_approves_an_adjustment()
    {
        var item = await new SalesTestData(factory, _ct).ItemAsync(price: 500m, stock: 6);
        const string form = "/Inventory/Adjustments/new";
        var main = await factory.QueryAsync(db => db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct));
        string path;

        using (var officer = await SignedInAsync(Roles.InventoryOfficer))
        {
            var page = await GetAsync(officer, form);
            Assert.Contains("Request adjustment", page, StringComparison.Ordinal);
            Assert.DoesNotContain(" style=\"", page, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(6, Regex.Matches(page, "name=\"Lines\\[[0-9]+\\]\\.Code\"").Count); // six blank rows, not the maximum

            var refused = await officer.SubmitAsync(form, form, new Dictionary<string, string>
            {
                ["WarehouseId"] = $"{main}", ["Reason"] = "LossOrTheft", ["Notes"] = "Missing after the weekend", ["Lines[0].Code"] = item.Sku, ["Lines[0].QuantityChange"] = "-9",
            });
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            Assert.Contains("can be taken out", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync(_ct)), StringComparison.Ordinal);

            var created = await officer.SubmitAsync(form, form, new Dictionary<string, string>
            {
                ["WarehouseId"] = $"{main}", ["Reason"] = "LossOrTheft", ["Notes"] = "Missing after the weekend", ["Lines[0].Code"] = item.Sku, ["Lines[0].QuantityChange"] = "-2",
            });
            path = created.Headers.Location!.OriginalString;
            Assert.Matches("^/Inventory/Adjustments/[0-9]+$", path);
            var details = await GetAsync(officer, path);
            Assert.Contains("Waiting for approval", details, StringComparison.Ordinal);
            Assert.DoesNotContain("Approve and update stock", details, StringComparison.Ordinal);
        }

        Assert.Equal(6, await OnHandAsync(item.VariantId));
        using (var manager = await SignedInAsync(Roles.Manager))
        {
            Assert.Contains(path, await GetAsync(manager, "/Inventory/Adjustments?status=PendingApproval"), StringComparison.Ordinal);
            var page = await GetAsync(manager, path);
            var approved = await manager.SubmitAsync(path, $"{path}/approve", new Dictionary<string, string> { ["version"] = VersionPattern().Match(page).Groups[1].Value });
            Assert.Equal(path, approved.Headers.Location?.OriginalString);
            Assert.Contains("Posted", await GetAsync(manager, path), StringComparison.Ordinal);
        }

        Assert.Equal(4, await OnHandAsync(item.VariantId));
    }

    [Fact]
    public async Task Sales_staff_cannot_reach_adjustments()
    {
        using var client = await SignedInAsync(Roles.SalesEmployee);
        foreach (var path in new[] { "/Inventory/Adjustments", "/Inventory/Adjustments/new" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }

    [GeneratedRegex("name=\"version\" value=\"([^\"]+)\"")]
    private static partial Regex VersionPattern();
}
