using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Accounts;

public sealed class NotificationPageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(Roles.Manager)]
    [InlineData(Roles.SalesEmployee)]
    [InlineData(Roles.Supplier)]
    public async Task Every_role_sees_its_unread_count_in_the_bell(string role)
    {
        var (client, userId) = await SignedInAsync(role);
        using (client)
        {
            await AddAsync(userId, "Order needs approval", "/Purchasing/Orders/1");
            await AddAsync(userId, "Second one");

            var html = await client.GetStringAsync(new Uri("/Notifications", UriKind.Relative), _ct);

            Assert.Contains("aria-label=\"Notifications, 2 unread\"", html, StringComparison.Ordinal);
            Assert.Contains("Order needs approval", html, StringComparison.Ordinal);
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    [Fact]
    public async Task Opening_a_notification_marks_it_read_and_goes_to_its_page()
    {
        var (client, userId) = await SignedInAsync(Roles.Manager);
        using (client)
        {
            var id = await AddAsync(userId, "PO-1 needs approval", "/Purchasing/Orders/42");

            var response = await client.SubmitAsync("/Notifications", $"/Notifications/{id}/open", new Dictionary<string, string>());

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/Purchasing/Orders/42", response.Headers.Location?.OriginalString);
            Assert.True(await factory.QueryAsync(db => db.Notifications.Where(n => n.Id == id).Select(n => n.IsRead).SingleAsync(_ct)));
        }
    }

    [Fact]
    public async Task A_stored_link_to_another_site_is_never_followed()
    {
        var (client, userId) = await SignedInAsync(Roles.Manager);
        using (client)
        {
            var id = await AddAsync(userId, "Phish", "//evil.example/login");

            var response = await client.SubmitAsync("/Notifications", $"/Notifications/{id}/open", new Dictionary<string, string>());

            Assert.Equal("/Notifications", response.Headers.Location?.OriginalString);
        }
    }

    [Fact]
    public async Task Someone_elses_notification_is_a_404()
    {
        var (other, otherId) = await SignedInAsync(Roles.Manager);
        other.Dispose();
        var theirs = await AddAsync(otherId, "Private to them");
        var (client, _) = await SignedInAsync(Roles.Manager);
        using (client)
        {
            var open = await client.SubmitAsync("/Notifications", $"/Notifications/{theirs}/open", new Dictionary<string, string>());
            var read = await client.SubmitAsync("/Notifications", $"/Notifications/{theirs}/read", new Dictionary<string, string>());

            Assert.Equal(HttpStatusCode.NotFound, open.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
            Assert.DoesNotContain("Private to them", await client.GetStringAsync(new Uri("/Notifications", UriKind.Relative), _ct), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Mark_all_read_empties_the_unread_tab()
    {
        var (client, userId) = await SignedInAsync(Roles.InventoryOfficer);
        using (client)
        {
            await AddAsync(userId, "One");
            await AddAsync(userId, "Two");

            await client.SubmitAsync("/Notifications", "/Notifications/read-all", new Dictionary<string, string>());

            var json = await client.GetStringAsync(new Uri("/Notifications/summary", UriKind.Relative), _ct);
            Assert.Equal("{\"unread\":0}", json);
            Assert.Contains("Nothing unread", await client.GetStringAsync(new Uri("/Notifications?unread=true", UriKind.Relative), _ct), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Signed_out_visitors_are_sent_to_sign_in()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync(new Uri("/Notifications/summary", UriKind.Relative), _ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_lockout_notifies_administrators_once()
    {
        var (admin, adminId) = await SignedInAsync(Roles.Admin);
        admin.Dispose();
        var victim = $"lck{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(victim, Roles.SalesEmployee);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        for (var i = 0; i < 7; i++)
        {
            await client.SignInAsync(victim, "Wrong-Pass1");
        }

        var messages = await factory.QueryAsync(db => db.Notifications.Where(n => n.UserId == adminId && n.Title == "Account locked: " + victim).CountAsync(_ct));
        Assert.Equal(1, messages);
    }

    private Task<long> AddAsync(string userId, string title, string? link = null) => factory.QueryAsync(async db =>
    {
        var n = new Notification { UserId = userId, Title = title, Message = "Details of " + title, Link = link, CreatedAt = DateTime.UtcNow };
        db.Notifications.Add(n);
        await db.SaveChangesAsync(_ct);
        return n.Id;
    });

    private async Task<(HttpClient Client, string UserId)> SignedInAsync(string role)
    {
        var userName = $"ntf{Guid.NewGuid():N}"[..12];
        var user = await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return (client, user.Id);
    }
}
