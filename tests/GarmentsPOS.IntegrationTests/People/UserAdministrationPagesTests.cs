using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.People;

/// <summary>Login administration pages (PPL-04): administrators only; new and reset passwords are temporary.</summary>
public sealed class UserAdministrationPagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"uad{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }

    private Task<int> EmployeeAsync() => factory.QueryAsync(async db =>
    {
        var employee = new Employee { EmployeeCode = "U" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), FullName = "New starter", Designation = "Sales associate", JoiningDate = new DateOnly(2025, 1, 1) };
        db.Employees.Add(employee);
        await db.SaveChangesAsync(_ct);
        return employee.Id;
    });

    [Fact]
    public async Task An_administrator_creates_a_login_that_must_choose_its_own_password_then_resets_it()
    {
        var employee = await EmployeeAsync();
        var userName = $"new{Guid.NewGuid():N}"[..12];
        using var admin = await SignedInAsync(Roles.Admin);

        var created = await admin.SubmitAsync("/Admin/Users/new", "/Admin/Users/new", new Dictionary<string, string>
        {
            ["UserName"] = userName,
            ["FullName"] = "New starter",
            ["Email"] = userName + "@shop.test",
            ["Role"] = Roles.SalesEmployee,
            ["EmployeeId"] = employee.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["TemporaryPassword"] = "Welcome-2026",
        });
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var detailsUrl = created.Headers.Location!.OriginalString;
        var details = await admin.GetStringAsync(new Uri(detailsUrl, UriKind.Relative), _ct);
        Assert.Contains("Must choose a new password", details, StringComparison.Ordinal);
        Assert.Contains("Sales employee", details, StringComparison.Ordinal);

        using (var starter = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }))
        {
            var signIn = await starter.SignInAsync(userName, "Welcome-2026");
            Assert.Contains("ChangePassword", signIn.Headers.Location?.OriginalString ?? "", StringComparison.OrdinalIgnoreCase);
        }

        var reset = await admin.SubmitAsync(detailsUrl, detailsUrl + "/reset-password", new Dictionary<string, string>
        {
            ["temporaryPassword"] = "Second-Go-77",
            ["stamp"] = await factory.QueryAsync(db => db.Users.Where(u => u.UserName == userName).Select(u => u.ConcurrencyStamp!).SingleAsync(_ct)),
        });
        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        using var again = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("ChangePassword", (await again.SignInAsync(userName, "Second-Go-77")).Headers.Location?.OriginalString ?? "", StringComparison.OrdinalIgnoreCase);

        foreach (var path in new[] { "/Admin/Users", detailsUrl, "/Admin/Users/new", detailsUrl + "/edit" })
        {
            var html = await admin.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    [Fact]
    public async Task A_login_for_a_sales_role_without_an_employee_is_refused_on_the_form()
    {
        using var admin = await SignedInAsync(Roles.Admin);
        var userName = $"bad{Guid.NewGuid():N}"[..12];

        var response = await admin.SubmitAsync("/Admin/Users/new", "/Admin/Users/new", new Dictionary<string, string>
        {
            ["UserName"] = userName, ["FullName"] = "No employee", ["Email"] = userName + "@shop.test", ["Role"] = Roles.SalesEmployee, ["TemporaryPassword"] = "Welcome-2026",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(_ct);
        Assert.Contains("Choose the employee this login belongs to", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Welcome-2026", html, StringComparison.Ordinal); // the password is never echoed
        Assert.False(await factory.QueryAsync(db => db.Users.AnyAsync(u => u.UserName == userName, _ct)));
    }

    [Theory]
    [InlineData(Roles.Manager)]
    [InlineData(Roles.SalesEmployee)]
    [InlineData(Roles.Supplier)]
    public async Task Only_administrators_reach_user_management(string role)
    {
        using var client = await SignedInAsync(role);

        var response = await client.GetAsync(new Uri("/Admin/Users", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }
}
