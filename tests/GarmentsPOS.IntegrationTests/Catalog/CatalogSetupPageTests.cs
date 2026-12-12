using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Catalog;

public sealed class CatalogSetupPageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Starter_data_is_listed_on_each_tab()
    {
        using var client = await SignedInAsync(Roles.Manager);

        var groups = await client.GetStringAsync(new Uri("/Catalog/Setup", UriKind.Relative), _ct);
        var sizes = await client.GetStringAsync(new Uri("/Catalog/Setup/sizes", UriKind.Relative), _ct);
        var colours = await client.GetStringAsync(new Uri("/Catalog/Setup/colours", UriKind.Relative), _ct);

        Assert.Contains("Menswear", groups, StringComparison.Ordinal);
        Assert.Contains("Waist (inches)", sizes, StringComparison.Ordinal);
        Assert.Contains("fill=\"#1E3A8A\"", colours, StringComparison.Ordinal);
        Assert.Contains("Add colour", colours, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_manager_adds_edits_and_removes_a_brand_through_the_forms()
    {
        using var client = await SignedInAsync(Roles.Manager);
        var name = $"Brand {Guid.NewGuid():N}"[..14];

        var create = await client.SubmitAsync("/Catalog/Setup/brands/new", "/Catalog/Setup/brands/new", new Dictionary<string, string>
        {
            ["Name"] = name,
            ["IsActive"] = "true",
        });
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        var list = await client.GetStringAsync(new Uri("/Catalog/Setup/brands", UriKind.Relative), _ct);
        Assert.Contains(name, list, StringComparison.Ordinal);
        Assert.Contains($"Added the brand", list, StringComparison.Ordinal);

        var id = await factory.QueryAsync(db => db.Brands.Where(b => b.Name == name).Select(b => b.Id).SingleAsync(_ct));
        var edit = await client.SubmitAsync($"/Catalog/Setup/brands/{id}/edit", $"/Catalog/Setup/brands/{id}/edit", new Dictionary<string, string>
        {
            ["Name"] = name + " Co",
            ["IsActive"] = "false",
        });
        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
        Assert.False(await factory.QueryAsync(db => db.Brands.Where(b => b.Id == id).Select(b => b.IsActive).SingleAsync(_ct)));

        var delete = await client.SubmitAsync("/Catalog/Setup/brands", $"/Catalog/Setup/brands/{id}/delete", new Dictionary<string, string>());
        Assert.Equal(HttpStatusCode.Redirect, delete.StatusCode);
        Assert.False(await factory.QueryAsync(db => db.Brands.AnyAsync(b => b.Id == id, _ct)));
    }

    [Theory]
    [InlineData("item-groups")]
    [InlineData("categories")]
    [InlineData("brands")]
    [InlineData("sizes")]
    [InlineData("colours")]
    public async Task Every_list_accepts_a_new_entry_through_its_form(string kind)
    {
        // Regression: the URL slug must not be bound into the form model ("colours" is not an enum name).
        using var client = await SignedInAsync(Roles.Manager);
        var name = $"New {Guid.NewGuid():N}"[..12];
        var groupId = await factory.QueryAsync(db => db.ItemGroups.Select(g => g.Id).FirstAsync(_ct));

        var response = await client.SubmitAsync($"/Catalog/Setup/{kind}/new", $"/Catalog/Setup/{kind}/new", new Dictionary<string, string>
        {
            ["Name"] = name,
            ["ItemGroupId"] = groupId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["SizeGroup"] = "Alpha",
            ["SortOrder"] = "5",
            ["HexCode"] = "#123ABC",
            ["IsActive"] = "true",
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/Catalog/Setup/{kind}", response.Headers.Location?.OriginalString);
        Assert.Contains(name, await client.GetStringAsync(new Uri($"/Catalog/Setup/{kind}?q={name}", UriKind.Relative), _ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Validation_errors_are_shown_on_the_form()
    {
        using var client = await SignedInAsync(Roles.Admin);

        var response = await client.SubmitAsync("/Catalog/Setup/colours/new", "/Catalog/Setup/colours/new", new Dictionary<string, string>
        {
            ["Name"] = "Navy",
            ["HexCode"] = "blue",
            ["IsActive"] = "true",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("6 hexadecimal digits", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Duplicate_names_are_reported_on_the_form()
    {
        using var client = await SignedInAsync(Roles.Manager);

        var response = await client.SubmitAsync("/Catalog/Setup/colours/new", "/Catalog/Setup/colours/new", new Dictionary<string, string>
        {
            ["Name"] = "navy",
            ["IsActive"] = "true",
        });

        Assert.Contains("already exists", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Removing_a_group_that_still_has_categories_explains_why_it_was_refused()
    {
        using var client = await SignedInAsync(Roles.Manager);
        var menswear = await factory.QueryAsync(db => db.ItemGroups.Where(g => g.Name == "Menswear").Select(g => g.Id).SingleAsync(_ct));

        await client.SubmitAsync("/Catalog/Setup", $"/Catalog/Setup/item-groups/{menswear}/delete", new Dictionary<string, string>());
        var page = await client.GetStringAsync(new Uri("/Catalog/Setup/item-groups", UriKind.Relative), _ct);

        Assert.Contains("still has categories", page, StringComparison.Ordinal);
        Assert.True(await factory.QueryAsync(db => db.ItemGroups.AnyAsync(g => g.Id == menswear, _ct)));
    }

    [Theory]
    [InlineData(Roles.InventoryOfficer)]
    [InlineData(Roles.SalesEmployee)]
    public async Task Staff_without_catalog_manage_can_view_but_not_change(string role)
    {
        using var client = await SignedInAsync(role);

        var page = await client.GetAsync(new Uri("/Catalog/Setup/brands", UriKind.Relative), _ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.DoesNotContain("Add brand", await page.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);

        var form = await client.GetAsync(new Uri("/Catalog/Setup/brands/new", UriKind.Relative), _ct);
        Assert.Equal(HttpStatusCode.Redirect, form.StatusCode);
        Assert.StartsWith("http://localhost/Account/AccessDenied", form.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Suppliers_cannot_open_catalog_setup()
    {
        using var client = await SignedInAsync(Roles.Supplier);

        var response = await client.GetAsync(new Uri("/Catalog/Setup", UriKind.Relative), _ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_lists_return_404()
    {
        using var client = await SignedInAsync(Roles.Manager);

        var response = await client.GetAsync(new Uri("/Catalog/Setup/widgets", UriKind.Relative), _ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Catalog_pages_contain_no_inline_code_blocked_by_the_CSP()
    {
        using var client = await SignedInAsync(Roles.Manager);

        foreach (var path in new[] { "/Catalog/Setup", "/Catalog/Setup/colours", "/Catalog/Setup/categories/new" })
        {
            var html = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"cat{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }
}
