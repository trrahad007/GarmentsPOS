using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.People;

/// <summary>Employee pages (PPL-03): administrators manage, managers read (national ID masked), others are refused.</summary>
public sealed class EmployeePagesTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<HttpClient> SignedInAsync(string role)
    {
        var userName = $"emp{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }

    [Fact]
    public async Task An_administrator_adds_an_employee_and_a_manager_reads_it_with_the_national_id_masked()
    {
        var name = "Employee " + Guid.NewGuid().ToString("N")[..6];
        using var admin = await SignedInAsync(Roles.Admin);

        var response = await admin.SubmitAsync("/People/Employees/new", "/People/Employees/new", new Dictionary<string, string>
        {
            ["FullName"] = name,
            ["Designation"] = "Store keeper",
            ["Phone"] = "01811-222333",
            ["JoiningDate"] = "2025-06-01",
            ["Status"] = "Active",
            ["NationalId"] = "5550001234567",
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var url = response.Headers.Location!.OriginalString;
        Assert.StartsWith("/People/Employees/", url, StringComparison.Ordinal);
        var adminPage = await admin.GetStringAsync(new Uri(url, UriKind.Relative), _ct);
        Assert.Contains("5550001234567", adminPage, StringComparison.Ordinal);
        Assert.Contains("Store keeper", adminPage, StringComparison.Ordinal);

        using var manager = await SignedInAsync(Roles.Manager);
        var managerPage = await manager.GetStringAsync(new Uri(url, UriKind.Relative), _ct);
        Assert.DoesNotContain("5550001234567", managerPage, StringComparison.Ordinal);
        Assert.Contains("4567", managerPage, StringComparison.Ordinal);
        Assert.DoesNotContain("/edit", managerPage, StringComparison.Ordinal);
        var list = await manager.GetStringAsync(new Uri("/People/Employees?q=" + Uri.EscapeDataString(name), UriKind.Relative), _ct);
        Assert.Contains(name, list, StringComparison.Ordinal);
        Assert.DoesNotContain("Add employee", list, StringComparison.Ordinal);
        var denied = await manager.GetAsync(new Uri("/People/Employees/new", UriKind.Relative), _ct);
        Assert.StartsWith("http://localhost/Account/AccessDenied", denied.Headers.Location?.ToString(), StringComparison.Ordinal);

        foreach (var html in new[] { adminPage, managerPage, list, await admin.GetStringAsync(new Uri("/People/Employees/new", UriKind.Relative), _ct) })
        {
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    [Fact]
    public async Task A_terminated_employee_cannot_sign_in()
    {
        var userName = $"trm{Guid.NewGuid():N}"[..12];
        var employeeId = await factory.QueryAsync(async db =>
        {
            var employee = new Employee { EmployeeCode = "T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), FullName = "To leave", Designation = "Clerk", JoiningDate = new DateOnly(2024, 1, 1) };
            db.Employees.Add(employee);
            await db.SaveChangesAsync(_ct);
            return employee.Id;
        });
        await factory.CreateUserAsync(userName, Roles.SalesEmployee, u => u.EmployeeId = employeeId);
        await factory.QueryAsync(db => db.Employees.Where(e => e.Id == employeeId)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.EmploymentStatus, EmploymentStatus.Terminated), _ct));

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await client.SignInAsync(userName, SqliteWebApplicationFactory.Password);

        Assert.NotEqual(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("deactivated", await response.Content.ReadAsStringAsync(_ct), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(Roles.SalesEmployee)]
    [InlineData(Roles.InventoryOfficer)]
    public async Task Other_staff_cannot_open_employee_records(string role)
    {
        using var client = await SignedInAsync(role);

        var response = await client.GetAsync(new Uri("/People/Employees", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }
}
