using System.Globalization;
using System.Net;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.IntegrationTests.Sales;

/// <summary>The cash register pages (POS-01): who may use them and what opening and closing do.</summary>
public sealed class CashRegisterPageTests(SqliteWebApplicationFactory factory) : IClassFixture<SqliteWebApplicationFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_salesperson_opens_and_closes_a_register()
    {
        var register = await RegisterAsync();
        using var client = await StaffAsync(Roles.SalesEmployee);
        Assert.Contains("Open a register", await client.GetStringAsync(new Uri("/Sales/Register", UriKind.Relative), _ct), StringComparison.Ordinal);

        var opened = await client.SubmitAsync("/Sales/Register", "/Sales/Register/open", new Dictionary<string, string>
        {
            ["Open.RegisterId"] = register.ToString(CultureInfo.InvariantCulture),
            ["Open.OpeningFloat"] = "1500",
        });
        Assert.Equal("/Sales/Register", opened.Headers.Location?.OriginalString);
        var page = await client.GetStringAsync(new Uri("/Sales/Register", UriKind.Relative), _ct);
        Assert.Contains("Close the register", page, StringComparison.Ordinal);
        var session = await factory.QueryAsync(db => db.CashRegisterSessions.Where(s => s.CashRegisterId == register).Select(s => new { s.Id, s.Version }).SingleAsync(_ct));

        var closed = await client.SubmitAsync("/Sales/Register", $"/Sales/Register/{session.Id}/close", new Dictionary<string, string>
        {
            ["Close.Version"] = session.Version.ToString(),
            ["Close.CountedCash"] = "1480.50",
        });

        Assert.Equal($"/Sales/Register/Sessions/{session.Id}", closed.Headers.Location?.OriginalString);
        Assert.Contains("Short ৳19.50", WebUtility.HtmlDecode(await client.GetStringAsync(new Uri($"/Sales/Register/Sessions/{session.Id}", UriKind.Relative), _ct)), StringComparison.Ordinal);
        Assert.Equal(CashRegisterSessionStatus.Closed, await factory.QueryAsync(db => db.CashRegisterSessions.Where(s => s.Id == session.Id).Select(s => s.Status).SingleAsync(_ct)));
    }

    [Fact]
    public async Task Opening_without_a_float_shows_a_message_and_opens_nothing()
    {
        var register = await RegisterAsync();
        using var client = await StaffAsync(Roles.SalesEmployee);

        var response = await client.SubmitAsync("/Sales/Register", "/Sales/Register/open", new Dictionary<string, string>
        {
            ["Open.RegisterId"] = register.ToString(CultureInfo.InvariantCulture),
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Enter the cash in the drawer", await response.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
        Assert.False(await factory.QueryAsync(db => db.CashRegisterSessions.AnyAsync(s => s.CashRegisterId == register, _ct)));
    }

    [Theory]
    [InlineData(Roles.InventoryOfficer)]
    [InlineData(Roles.Admin)]
    public async Task Roles_that_do_not_sell_cannot_operate_a_register(string role)
    {
        using var client = await StaffAsync(role);

        var response = await client.GetAsync(new Uri("/Sales/Register", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", response.Headers.Location?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Salespeople_cannot_list_sessions_or_open_someone_elses()
    {
        var register = await RegisterAsync();
        var othersSession = await OpenSessionDirectlyAsync(register);
        using var client = await StaffAsync(Roles.SalesEmployee);

        var list = await client.GetAsync(new Uri("/Sales/Register/Sessions", UriKind.Relative), _ct);
        var details = await client.GetAsync(new Uri($"/Sales/Register/Sessions/{othersSession}", UriKind.Relative), _ct);

        Assert.StartsWith("http://localhost/Account/AccessDenied", list.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, details.StatusCode);
    }

    [Theory]
    [InlineData(Roles.Manager)]
    [InlineData(Roles.Admin)]
    public async Task Managers_and_admins_see_every_session(string role)
    {
        var register = await RegisterAsync();
        var session = await OpenSessionDirectlyAsync(register);
        using var client = await StaffAsync(role);

        var list = await client.GetStringAsync(new Uri("/Sales/Register/Sessions?status=Open", UriKind.Relative), _ct);
        var details = await client.GetStringAsync(new Uri($"/Sales/Register/Sessions/{session}", UriKind.Relative), _ct);

        Assert.Contains($"/Sales/Register/Sessions/{session}", list, StringComparison.Ordinal);
        Assert.Contains("Close this session for", details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_manager_force_closes_a_forgotten_session_with_a_reason()
    {
        var register = await RegisterAsync();
        var session = await OpenSessionDirectlyAsync(register);
        var version = await factory.QueryAsync(db => db.CashRegisterSessions.Where(s => s.Id == session).Select(s => s.Version).SingleAsync(_ct));
        using var client = await StaffAsync(Roles.Manager);

        var noReason = await client.SubmitAsync($"/Sales/Register/Sessions/{session}", $"/Sales/Register/Sessions/{session}/force-close", new Dictionary<string, string>
        {
            ["Close.Version"] = version.ToString(),
            ["Close.CountedCash"] = "1000",
        });
        Assert.Contains("say why", await noReason.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);

        var closed = await client.SubmitAsync($"/Sales/Register/Sessions/{session}", $"/Sales/Register/Sessions/{session}/force-close", new Dictionary<string, string>
        {
            ["Close.Version"] = version.ToString(),
            ["Close.CountedCash"] = "1000",
            ["Close.Reason"] = "Shift ended without closing",
        });

        Assert.Equal(HttpStatusCode.Redirect, closed.StatusCode);
        var stored = await factory.QueryAsync(db => db.CashRegisterSessions.AsNoTracking().SingleAsync(s => s.Id == session, _ct));
        Assert.Equal((CashRegisterSessionStatus.Closed, "Shift ended without closing"), (stored.Status, stored.ForceCloseReason));
    }

    [Fact]
    public async Task Register_pages_contain_no_inline_code()
    {
        var register = await RegisterAsync();
        var session = await OpenSessionDirectlyAsync(register);
        using var seller = await StaffAsync(Roles.SalesEmployee);
        using var manager = await StaffAsync(Roles.Manager);

        foreach (var (client, path) in new[] { (seller, "/Sales/Register"), (manager, "/Sales/Register/Sessions"), (manager, $"/Sales/Register/Sessions/{session}") })
        {
            var html = await client.GetStringAsync(new Uri(path, UriKind.Relative), _ct);
            Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<script(?![^>]*\\ssrc=)", html);
        }
    }

    private Task<int> RegisterAsync() => factory.QueryAsync(async db =>
    {
        var main = await db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        var register = new CashRegister { Name = "Till " + Guid.NewGuid().ToString("N")[..6], WarehouseId = main };
        db.CashRegisters.Add(register);
        await db.SaveChangesAsync(_ct);
        return register.Id;
    });

    private Task<int> EmployeeAsync() => factory.QueryAsync(async db =>
    {
        var code = "E" + Guid.NewGuid().ToString("N")[..8];
        var employee = new Employee { EmployeeCode = code, FullName = "Employee " + code, Designation = "Staff" };
        db.Employees.Add(employee);
        await db.SaveChangesAsync(_ct);
        return employee.Id;
    });

    /// <summary>A session opened by some other employee.</summary>
    private async Task<int> OpenSessionDirectlyAsync(int register)
    {
        var employee = await EmployeeAsync();
        return await factory.QueryAsync(async db =>
        {
            var session = new CashRegisterSession { CashRegisterId = register, OpenedByEmployeeId = employee, OpenedAt = DateTime.UtcNow, OpeningFloat = 1000m };
            db.CashRegisterSessions.Add(session);
            await db.SaveChangesAsync(_ct);
            return session.Id;
        });
    }

    private async Task<HttpClient> StaffAsync(string role)
    {
        var employee = await EmployeeAsync();
        var userName = $"reg{Guid.NewGuid():N}"[..12];
        await factory.CreateUserAsync(userName, role, u => u.EmployeeId = employee);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.SignInAsync(userName, SqliteWebApplicationFactory.Password)).StatusCode);
        return client;
    }
}
