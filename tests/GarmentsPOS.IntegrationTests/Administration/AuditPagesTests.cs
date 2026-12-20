using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GarmentsPOS.IntegrationTests.Administration;

/// <summary>The audit log pages (SYS-01): managers see business records, administrators everything, others nothing.</summary>
public sealed class AuditPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private Task<(long Business, long Account, string Tag)> EntriesAsync() => factory.QueryAsync(async db =>
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var business = new AuditLog { EntityName = "Supplier", EntityId = "S" + tag, Action = AuditAction.Update, OldValues = $$"""{"SupplierName":"Old {{tag}}"}""", NewValues = $$"""{"SupplierName":"New {{tag}}"}""", UserName = "mgr" + tag, CreatedAt = DateTime.UtcNow };
        var account = new AuditLog { EntityName = "ApplicationUser", EntityId = "U" + tag, Action = AuditAction.Update, OldValues = """{"IsActive":true}""", NewValues = """{"IsActive":false}""", UserName = "adm" + tag, CreatedAt = DateTime.UtcNow };
        db.AuditLogs.AddRange(business, account);
        await db.SaveChangesAsync(_ct);
        return (business.Id, account.Id, tag);
    });

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"aud{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }

    [Fact]
    public async Task A_manager_sees_business_entries_but_not_account_changes()
    {
        var (business, account, tag) = await EntriesAsync();
        using var client = await SignedInAsync(Roles.Manager);

        var list = await client.GetStringAsync(new Uri($"/Administration/Audit?entityId=S{tag}", UriKind.Relative), _ct);
        Assert.Contains("Supplier #S" + tag, list, StringComparison.Ordinal);
        Assert.Contains("administrators only", list, StringComparison.Ordinal);
        Assert.DoesNotContain("U" + tag, await client.GetStringAsync(new Uri($"/Administration/Audit?user=adm{tag}", UriKind.Relative), _ct), StringComparison.Ordinal);

        var details = await client.GetStringAsync(new Uri($"/Administration/Audit/{business}", UriKind.Relative), _ct);
        Assert.Contains("Old " + tag, details, StringComparison.Ordinal);
        Assert.Contains("New " + tag, details, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri($"/Administration/Audit/{account}", UriKind.Relative), _ct)).StatusCode);

        foreach (var html in new[] { list, details })
        {
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    [Fact]
    public async Task An_administrator_sees_account_changes_too()
    {
        var (_, account, tag) = await EntriesAsync();
        using var client = await SignedInAsync(Roles.Admin);

        Assert.Contains("ApplicationUser #U" + tag, await client.GetStringAsync(new Uri($"/Administration/Audit?user=adm{tag}", UriKind.Relative), _ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri($"/Administration/Audit/{account}", UriKind.Relative), _ct)).StatusCode);
        Assert.Contains("/Administration/Audit", await client.GetStringAsync(new Uri("/Admin/Dashboard", UriKind.Relative), _ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Roles.SalesEmployee)]
    [InlineData(Roles.InventoryOfficer)]
    [InlineData(Roles.Supplier)]
    public async Task Other_roles_cannot_open_the_audit_log(string role)
    {
        var (business, _, _) = await EntriesAsync();
        using var client = await SignedInAsync(role);

        foreach (var path in new[] { "/Administration/Audit", $"/Administration/Audit/{business}" })
        {
            var response = await client.GetAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
        }
    }
}
