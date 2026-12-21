using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GarmentsPOS.IntegrationTests.Reports;

/// <summary>The purchasing report page (RPT-03): money owed only for finance roles, sales staff refused.</summary>
public sealed class PurchasingReportPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"prr{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }

    [Theory]
    [InlineData(Roles.Manager)]
    [InlineData(Roles.InventoryOfficer)]
    public async Task Purchasing_staff_open_the_report(string role)
    {
        using var client = await SignedInAsync(role);

        var response = await client.GetAsync(new Uri("/Reports/Purchasing?preset=Custom&from=2026-12-01&to=2026-12-31", UriKind.Relative), _ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(_ct);
        Assert.Contains("Purchasing report", html, StringComparison.Ordinal);
        Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
    }

    [Fact]
    public async Task A_reversed_range_is_explained()
    {
        using var client = await SignedInAsync(Roles.Manager);

        var html = await client.GetStringAsync(new Uri("/Reports/Purchasing?preset=Custom&from=2026-12-10&to=2026-12-01", UriKind.Relative), _ct);

        Assert.Contains("the end not before the start", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sales_staff_cannot_open_the_purchasing_report()
    {
        using var client = await SignedInAsync(Roles.SalesEmployee);

        var response = await client.GetAsync(new Uri("/Reports/Purchasing", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }
}
