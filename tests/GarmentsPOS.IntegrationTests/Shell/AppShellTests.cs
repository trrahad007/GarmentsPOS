using System.Net;
using System.Text.RegularExpressions;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GarmentsPOS.IntegrationTests.Shell;

public sealed partial class AppShellTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private static readonly Dictionary<string, (string Area, string Title)> Dashboards = new()
    {
        [Roles.Admin] = ("/Admin", "Admin dashboard"),
        [Roles.Manager] = ("/Manager", "Manager dashboard"),
        [Roles.SalesEmployee] = ("/Sales", "Sales dashboard"),
        [Roles.InventoryOfficer] = ("/Inventory", "Inventory dashboard"),
        [Roles.Supplier] = ("/Supplier", "Supplier dashboard"),
    };

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public static TheoryData<string> AllRoles => new(Roles.All);

    [GeneratedRegex("href=\"(/[^\"#?]*)\"")]
    private static partial Regex Links();

    [GeneratedRegex("<nav class=\"gp-sidebar__nav\">(.*?)</nav>", RegexOptions.Singleline)]
    private static partial Regex SidebarNav();

    [Theory]
    [MemberData(nameof(AllRoles))]
    public async Task Each_role_lands_on_its_own_dashboard_and_cannot_open_the_others(string role)
    {
        using var client = await SignedInClientAsync(role);

        var home = await client.GetAsync(new Uri("/", UriKind.Relative), _ct);
        Assert.Equal(Dashboards[role].Area, home.Headers.Location?.OriginalString);

        foreach (var (otherRole, (area, title)) in Dashboards)
        {
            var response = await client.GetAsync(new Uri(area, UriKind.Relative), _ct);
            if (otherRole == role)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Contains($"<h1>{title}</h1>", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
                Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [MemberData(nameof(AllRoles))]
    public async Task Every_sidebar_link_opens_a_page(string role)
    {
        using var client = await SignedInClientAsync(role);
        var html = await client.GetStringAsync(new Uri(Dashboards[role].Area, UriKind.Relative), _ct);

        var nav = SidebarNav().Match(html);
        Assert.True(nav.Success, "Sidebar navigation not found.");
        var links = Links().Matches(nav.Groups[1].Value).Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(links);

        foreach (var link in links)
        {
            var response = await client.GetAsync(new Uri(link, UriKind.Relative), _ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{role}: sidebar link {link} returned {(int)response.StatusCode}.");
        }
    }

    [Fact]
    public async Task Shell_shows_the_user_role_and_business_date()
    {
        using var client = await SignedInClientAsync(Roles.InventoryOfficer);

        var html = await client.GetStringAsync(new Uri("/Inventory", UriKind.Relative), _ct);

        Assert.Contains("Inventory Officer", html, StringComparison.Ordinal);
        Assert.Contains("<time datetime=\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-current=\"page\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Admin_dashboard_lists_real_sign_in_activity()
    {
        using var client = await SignedInClientAsync(Roles.Admin);

        var html = await client.GetStringAsync(new Uri("/Admin", UriKind.Relative), _ct);

        Assert.Contains("Recent sign-in activity", html, StringComparison.Ordinal);
        Assert.Contains("Signed in", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Supplier_dashboard_shows_only_the_signed_in_suppliers_company()
    {
        var mine = await AddSupplierAsync("SUP-9001", "Sylhet Garments Supply");
        await AddSupplierAsync("SUP-9002", "Rival Textiles Ltd");
        var userName = $"sup{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.Supplier, u => u.SupplierId = mine);
        using var client = NewClient();
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

        var html = await client.GetStringAsync(new Uri("/Supplier", UriKind.Relative), _ct);

        Assert.Contains("Sylhet Garments Supply", html, StringComparison.Ordinal);
        Assert.Contains("SUP-9001", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Rival Textiles", html, StringComparison.Ordinal);
        Assert.DoesNotContain("SUP-9002", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_user_without_a_role_is_told_so()
    {
        var userName = $"norole{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role: null);
        using var client = NewClient();
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

        var html = await client.GetStringAsync(new Uri("/", UriKind.Relative), _ct);

        Assert.Contains("Your account has no role yet", html, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(AllRoles))]
    public async Task Dashboards_contain_no_inline_code_blocked_by_the_CSP(string role)
    {
        using var client = await SignedInClientAsync(role);

        var html = await client.GetStringAsync(new Uri(Dashboards[role].Area, UriKind.Relative), _ct);

        Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        Assert.DoesNotContain("&amp;apos;", html, StringComparison.Ordinal);
    }

    private HttpClient NewClient() => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<HttpClient> SignedInClientAsync(string role)
    {
        var userName = $"{role[..3].ToLowerInvariant()}{Guid.NewGuid():N}"[..14];
        await factory.CreateUserAsync(userName, role);
        var client = NewClient();
        var response = await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }

    private async Task<int> AddSupplierAsync(string code, string name) =>
        await factory.QueryAsync(async db =>
        {
            var supplier = new Supplier { SupplierCode = code, SupplierName = name, CompanyName = name };
            db.Suppliers.Add(supplier);
            await db.SaveChangesAsync(_ct);
            return supplier.Id;
        });
}
