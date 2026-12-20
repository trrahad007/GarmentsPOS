using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Administration;

/// <summary>The admin dashboard (DSH-03): account figures, today's sales, recent changes and system links, from real data.</summary>
public sealed class AdminDashboardPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_admin_dashboard_shows_sign_ins_today_and_recent_changes()
    {
        var userName = $"adm{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.Admin);
        using (var wrong = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }))
        {
            await wrong.SignInAsync(userName, "Not-The-Password-1"); // one failed sign-in
        }

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);

        var html = await client.GetStringAsync(new Uri("/Admin/Dashboard", UriKind.Relative), _ct);

        var failed = await factory.QueryAsync(db => db.UserActivityLogs.CountAsync(a => a.Activity == GarmentsPOS.Domain.Administration.UserActivity.LoginFailed, _ct));
        Assert.True(failed >= 1);
        Assert.Contains("Failed sign-ins", html, StringComparison.Ordinal);
        Assert.Contains("Temporary passwords", html, StringComparison.Ordinal);
        Assert.Contains("id=\"adm-today\"", html, StringComparison.Ordinal); // admins hold reports.sales
        Assert.Contains("Recent changes", html, StringComparison.Ordinal);
        foreach (var link in new[] { "/Administration/Health", "/Administration/Settings", "/Administration/Till", "/Admin/Users/new", "/Administration/Audit" })
        {
            Assert.Contains($"href=\"{link}\"", html, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
    }

    [Fact]
    public async Task A_manager_cannot_open_the_admin_dashboard()
    {
        var userName = $"mgr{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, Roles.Manager);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

        var response = await client.GetAsync(new Uri("/Admin/Dashboard", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }
}
