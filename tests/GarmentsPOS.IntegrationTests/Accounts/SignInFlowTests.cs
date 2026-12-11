using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Accounts;

/// <summary>End-to-end sign-in, sign-out, lockout, deactivation and access-denied behaviour through the real pages.</summary>
public sealed class SignInFlowTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private HttpClient NewClient() => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task Sign_in_page_renders_a_protected_form()
    {
        using var client = NewClient();

        var html = await client.GetStringAsync(new Uri("/Account/Login", UriKind.Relative), _ct);

        Assert.Contains("<h1>Sign in</h1>", html, StringComparison.Ordinal);
        Assert.Contains("autocomplete=\"current-password\"", html, StringComparison.Ordinal);
        Assert.NotEmpty(HtmlForms.AntiforgeryToken(html));
    }

    [Fact]
    public async Task Valid_credentials_sign_in_and_show_the_home_page()
    {
        await factory.CreateUserAsync("rahim", Roles.SalesEmployee);
        using var client = NewClient();

        var response = await client.SignInAsync("rahim", SqliteWebApplicationFactory.Password);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("GarmentsPOS.Auth=", StringComparison.Ordinal) && c.Contains("httponly", StringComparison.OrdinalIgnoreCase));

        var home = await client.GetAsync(new Uri("/", UriKind.Relative), _ct);
        Assert.Equal("/Sales", home.Headers.Location?.OriginalString);
        var dashboard = await client.GetStringAsync(new Uri("/Sales", UriKind.Relative), _ct);
        Assert.Contains("rahim Test", dashboard, StringComparison.Ordinal);
        Assert.Contains("Sales Employee", dashboard, StringComparison.Ordinal);

        var activity = await factory.QueryAsync(db => db.UserActivityLogs.Where(a => a.UserName == "rahim").Select(a => a.Activity).ToListAsync(_ct));
        Assert.Contains(UserActivity.LoginSucceeded, activity);
        var user = await factory.QueryAsync(db => db.Users.SingleAsync(u => u.UserName == "rahim", _ct));
        Assert.NotNull(user.LastLoginAt);
    }

    [Fact]
    public async Task Users_can_sign_in_with_their_email_address()
    {
        await factory.CreateUserAsync("salma");
        using var client = NewClient();

        var response = await client.SignInAsync("salma@shop.test", SqliteWebApplicationFactory.Password);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_user_get_the_same_message()
    {
        await factory.CreateUserAsync("karim");
        using var client = NewClient();

        var wrongPassword = await (await client.SignInAsync("karim", "Wrong-Pass1")).Content.ReadAsStringAsync(_ct);
        var unknownUser = await (await client.SignInAsync("nobody-here", "Wrong-Pass1")).Content.ReadAsStringAsync(_ct);

        Assert.Contains("The username or password is incorrect.", wrongPassword, StringComparison.Ordinal);
        Assert.Contains("The username or password is incorrect.", unknownUser, StringComparison.Ordinal);
        Assert.Equal(1, await factory.QueryAsync(db => db.UserActivityLogs.CountAsync(a => a.UserName == "nobody-here" && a.Activity == UserActivity.LoginFailed && a.UserId == null, _ct)));
    }

    [Fact]
    public async Task Local_return_urls_are_followed_and_external_ones_ignored()
    {
        await factory.CreateUserAsync("nadia");
        using var local = NewClient();
        using var external = NewClient();

        var toLocal = await local.SignInAsync("nadia", SqliteWebApplicationFactory.Password, "/Account/ChangePassword");
        var toExternal = await external.SignInAsync("nadia", SqliteWebApplicationFactory.Password, "https://evil.example/steal");

        Assert.Equal("/Account/ChangePassword", toLocal.Headers.Location?.OriginalString);
        Assert.Equal("/", toExternal.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Five_failed_attempts_lock_the_account_with_a_clear_message()
    {
        await factory.CreateUserAsync("locked");
        using var client = NewClient();

        string page = string.Empty;
        for (var i = 0; i < 5; i++)
        {
            page = await (await client.SignInAsync("locked", "Wrong-Pass1")).Content.ReadAsStringAsync(_ct);
        }

        Assert.Contains("This account is locked", page, StringComparison.Ordinal);
        var correct = await (await client.SignInAsync("locked", SqliteWebApplicationFactory.Password)).Content.ReadAsStringAsync(_ct);
        Assert.Contains("This account is locked", correct, StringComparison.Ordinal);
        Assert.True(await factory.QueryAsync(db => db.UserActivityLogs.AnyAsync(a => a.UserName == "locked" && a.Activity == UserActivity.LockedOut, _ct)));
    }

    [Fact]
    public async Task Deactivated_accounts_are_explained_only_to_someone_with_the_right_password()
    {
        await factory.CreateUserAsync("inactive", configure: u => u.IsActive = false);
        using var client = NewClient();

        var wrong = await (await client.SignInAsync("inactive", "Wrong-Pass1")).Content.ReadAsStringAsync(_ct);
        var right = await (await client.SignInAsync("inactive", SqliteWebApplicationFactory.Password)).Content.ReadAsStringAsync(_ct);

        Assert.Contains("The username or password is incorrect.", wrong, StringComparison.Ordinal);
        Assert.Contains("This account has been deactivated.", right, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(new Uri("/", UriKind.Relative), _ct)).StatusCode);
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        await factory.CreateUserAsync("leaver");
        using var client = NewClient();
        await client.SignInAsync("leaver", SqliteWebApplicationFactory.Password);

        var logout = await client.SubmitAsync("/Manager", "/Account/Logout", new Dictionary<string, string>());

        Assert.Equal("/Account/Login", logout.Headers.Location?.OriginalString);
        var home = await client.GetAsync(new Uri("/", UriKind.Relative), _ct);
        Assert.Equal(HttpStatusCode.Redirect, home.StatusCode);
        Assert.StartsWith("http://localhost/Account/Login", home.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.True(await factory.QueryAsync(db => db.UserActivityLogs.AnyAsync(a => a.UserName == "leaver" && a.Activity == UserActivity.Logout, _ct)));
    }

    [Fact]
    public async Task Posts_without_an_antiforgery_token_are_rejected()
    {
        using var client = NewClient();
        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["Login"] = "x", ["Password"] = "y" });

        var response = await client.PostAsync(new Uri("/Account/Login", UriKind.Relative), content, _ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("This form has expired", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_form_token_from_before_sign_in_is_refused_with_a_clear_page()
    {
        // Regression: a sign-in form opened before signing in (e.g. in another tab) carries a token for the
        // anonymous user; posting it afterwards fails antiforgery and must show the friendly page, not a blank 400.
        await factory.CreateUserAsync("twotabs");
        using var client = NewClient();
        var staleForm = await client.GetStringAsync(new Uri("/Account/Login", UriKind.Relative), _ct);
        await client.SignInAsync("twotabs", SqliteWebApplicationFactory.Password);

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Login"] = "twotabs",
            ["Password"] = SqliteWebApplicationFactory.Password,
            ["__RequestVerificationToken"] = HtmlForms.AntiforgeryToken(staleForm),
        });
        var response = await client.PostAsync(new Uri("/Account/Login", UriKind.Relative), content, _ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("This form has expired", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Access_denied_page_offers_a_way_back()
    {
        await factory.CreateUserAsync("viewer");
        using var client = NewClient();
        await client.SignInAsync("viewer", SqliteWebApplicationFactory.Password);

        var html = await client.GetStringAsync(new Uri("/Account/AccessDenied", UriKind.Relative), _ct);

        Assert.Contains("You don't have access to this page", html, StringComparison.Ordinal);
        Assert.Contains("Sign in as someone else", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_signed_in_user_visiting_the_sign_in_page_is_sent_home()
    {
        await factory.CreateUserAsync("returning");
        using var client = NewClient();
        await client.SignInAsync("returning", SqliteWebApplicationFactory.Password);

        var response = await client.GetAsync(new Uri("/Account/Login", UriKind.Relative), _ct);

        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }
}
