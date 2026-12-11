using System.Net;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Accounts;

public sealed class PasswordChangeTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private const string NewPassword = "Collection2027";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private HttpClient NewClient() => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task A_temporary_password_forces_a_change_before_anything_else()
    {
        await factory.CreateUserAsync("newstaff", configure: u => u.MustChangePassword = true);
        using var client = NewClient();

        var signIn = await client.SignInAsync("newstaff", SqliteWebApplicationFactory.Password);
        Assert.StartsWith("/Account/ChangePassword", signIn.Headers.Location?.OriginalString, StringComparison.Ordinal);

        // Any other page is redirected to the change-password page.
        var home = await client.GetAsync(new Uri("/", UriKind.Relative), _ct);
        Assert.Equal(HttpStatusCode.Redirect, home.StatusCode);
        Assert.StartsWith("/Account/ChangePassword", home.Headers.Location?.OriginalString, StringComparison.Ordinal);

        var page = await client.GetStringAsync(new Uri("/Account/ChangePassword", UriKind.Relative), _ct);
        Assert.Contains("Choose a new password", page, StringComparison.Ordinal);

        var change = await Change(client, SqliteWebApplicationFactory.Password, NewPassword);
        Assert.Equal(HttpStatusCode.Redirect, change.StatusCode);

        // The flag is gone from the session straight away.
        var after = await client.GetAsync(new Uri("/", UriKind.Relative), _ct);
        Assert.Equal("/Manager", after.Headers.Location?.OriginalString);
        var dashboard = await client.GetAsync(new Uri("/Manager", UriKind.Relative), _ct);
        Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);
        Assert.Contains("Your password has been changed.", await dashboard.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);

        var user = await factory.QueryAsync(db => db.Users.SingleAsync(u => u.UserName == "newstaff", _ct));
        Assert.False(user.MustChangePassword);
        Assert.True(await factory.QueryAsync(db => db.UserActivityLogs.AnyAsync(a => a.UserName == "newstaff" && a.Activity == UserActivity.PasswordChanged, _ct)));
    }

    [Fact]
    public async Task Wrong_current_password_is_reported()
    {
        await factory.CreateUserAsync("forgetful");
        using var client = NewClient();
        await client.SignInAsync("forgetful", SqliteWebApplicationFactory.Password);

        var response = await Change(client, "Not-My-Pass1", NewPassword);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Your current password is incorrect.", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reusing_the_current_password_is_refused()
    {
        await factory.CreateUserAsync("sameagain");
        using var client = NewClient();
        await client.SignInAsync("sameagain", SqliteWebApplicationFactory.Password);

        var response = await Change(client, SqliteWebApplicationFactory.Password, SqliteWebApplicationFactory.Password);

        Assert.Contains("different from your current one", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Weak_new_password_is_refused_with_the_policy_reason()
    {
        await factory.CreateUserAsync("weakling");
        using var client = NewClient();
        await client.SignInAsync("weakling", SqliteWebApplicationFactory.Password);

        var response = await Change(client, SqliteWebApplicationFactory.Password, "alllowercase1");

        var html = await response.Content.ReadAsStringAsync(_ct);
        Assert.Contains("uppercase", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Mismatched_confirmation_is_caught()
    {
        await factory.CreateUserAsync("typo");
        using var client = NewClient();
        await client.SignInAsync("typo", SqliteWebApplicationFactory.Password);

        var response = await client.SubmitAsync("/Account/ChangePassword", "/Account/ChangePassword", new Dictionary<string, string>
        {
            ["CurrentPassword"] = SqliteWebApplicationFactory.Password,
            ["NewPassword"] = NewPassword,
            ["ConfirmPassword"] = NewPassword + "x",
        });

        Assert.Contains("The two new passwords don&#x27;t match.", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> Change(HttpClient client, string current, string next) =>
        client.SubmitAsync("/Account/ChangePassword", "/Account/ChangePassword", new Dictionary<string, string>
        {
            ["CurrentPassword"] = current,
            ["NewPassword"] = next,
            ["ConfirmPassword"] = next,
        });
}
