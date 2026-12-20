using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Sales;

/// <summary>Register shifts (POS-01): opening, closing, variance, ownership and the one-open-session rules.</summary>
public sealed class CashRegisterServiceTests : IAsyncLifetime
{
    private const string Password = "Garments2026";
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _counter1;
    private int _counter2;
    private (int EmployeeId, string UserId) _rahim;
    private (int EmployeeId, string UserId) _farzana;
    private (int EmployeeId, string UserId) _manager;

    public async ValueTask InitializeAsync()
    {
        await _host.RoleSeeder.SeedAsync();
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _counter1 = await _host.Db.CashRegisters.Where(r => r.Name == "Counter 1").Select(r => r.Id).SingleAsync(_ct);
        _counter2 = await _host.Db.CashRegisters.Where(r => r.Name == "Counter 2").Select(r => r.Id).SingleAsync(_ct);
        _rahim = await StaffAsync("rahim", "Rahim Uddin", Roles.SalesEmployee);
        _farzana = await StaffAsync("farzana", "Farzana Akter", Roles.SalesEmployee);
        _manager = await StaffAsync("nusrat", "Nusrat Jahan", Roles.Manager);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private CashRegisterService Registers => _host.Scope.ServiceProvider.GetRequiredService<CashRegisterService>();

    private async Task<(int EmployeeId, string UserId)> StaffAsync(string userName, string name, string role)
    {
        var employee = new Employee { EmployeeCode = "EMP-" + userName, FullName = name, Designation = role };
        _host.Db.Employees.Add(employee);
        await _host.Db.SaveChangesAsync(_ct);
        var user = new ApplicationUser { UserName = userName, Email = userName + "@shop.test", FullName = name, IsActive = true, EmployeeId = employee.Id };
        Assert.True((await _host.Users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await _host.Users.AddToRoleAsync(user, role)).Succeeded);
        return (employee.Id, user.Id);
    }

    private void ActAs((int EmployeeId, string UserId) who, bool viewAll = false)
    {
        _host.User.UserId = who.UserId;
        _host.User.EmployeeId = who.EmployeeId;
        _host.User.Permissions.Clear();
        _host.User.Permissions.Add(Permissions.Sales.RegisterOperate);
        if (viewAll)
        {
            _host.User.Permissions.Add(Permissions.Sales.RegisterViewAll);
        }
    }

    private async Task<int> OpenAsync((int EmployeeId, string UserId) who, int register, decimal openingFloat = 2000m)
    {
        ActAs(who);
        var result = await Registers.OpenAsync(register, openingFloat, null, _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        _host.Db.ChangeTracker.Clear();
        return result.Value;
    }

    private Task<CashRegisterSession> SessionAsync(int id) => _host.Db.CashRegisterSessions.AsNoTracking().SingleAsync(s => s.Id == id, _ct);

    [Fact]
    public async Task Every_shop_starts_with_payment_methods_and_two_registers()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct); // a second run adds nothing

        var methods = await _host.Db.PaymentMethods.AsNoTracking().OrderBy(m => m.SortOrder).ToListAsync(_ct);
        Assert.Equal(["CASH", "CARD", "BKASH", "NAGAD", "BANK", "EXCHANGE"], methods.Select(m => m.Code));
        Assert.Equal(["CASH"], methods.Where(m => m.IsCash).Select(m => m.Code));
        Assert.Equal(["EXCHANGE"], methods.Where(m => m.IsInternal).Select(m => m.Code)); // exchange credit (RET-03): never on forms
        Assert.All(methods.Where(m => !m.IsCash && !m.IsInternal), m => Assert.True(m.RequiresReference));
        var main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        Assert.Equal(2, await _host.Db.CashRegisters.CountAsync(r => r.WarehouseId == main, _ct));
    }

    [Fact]
    public async Task Opening_records_the_float_and_marks_the_register_busy()
    {
        var id = await OpenAsync(_rahim, _counter1, 2500m);

        var session = await SessionAsync(id);
        Assert.Equal((_counter1, _rahim.EmployeeId, 2500m, CashRegisterSessionStatus.Open, _host.Clock.UtcNow),
            (session.CashRegisterId, session.OpenedByEmployeeId, session.OpeningFloat, session.Status, session.OpenedAt));
        var mine = await Registers.MyOpenSessionAsync(_ct);
        Assert.Equal((id, 2500m, true), (mine!.Id, mine.Cash.ExpectedCash, mine.IsMine));

        ActAs(_farzana);
        var counter1 = (await Registers.RegistersAsync(_ct)).Single(r => r.Id == _counter1);
        Assert.Equal((false, "Rahim Uddin"), (counter1.IsFree, counter1.OpenedBy));
        Assert.Null(await Registers.MyOpenSessionAsync(_ct));
    }

    [Fact]
    public async Task One_open_session_per_register_and_per_employee()
    {
        await OpenAsync(_rahim, _counter1);

        ActAs(_rahim);
        var second = await Registers.OpenAsync(_counter2, 0m, null, _ct);
        ActAs(_farzana);
        var busy = await Registers.OpenAsync(_counter1, 0m, null, _ct);

        Assert.Equal("register.already_open", second.Errors[0].Code);
        Assert.Contains("Counter 1", second.Errors[0].Message, StringComparison.Ordinal);
        Assert.Equal("register.busy", busy.Errors[0].Code);
        Assert.Contains("Rahim Uddin", busy.Errors[0].Message, StringComparison.Ordinal);
        Assert.True((await Registers.OpenAsync(_counter2, 0m, null, _ct)).IsSuccess);
    }

    [Fact]
    public async Task The_database_itself_refuses_a_second_open_session()
    {
        await OpenAsync(_rahim, _counter1);

        // Bypass the service, as a racing request would: the filtered unique indexes still say no.
        _host.Db.CashRegisterSessions.Add(new CashRegisterSession { CashRegisterId = _counter1, OpenedByEmployeeId = _farzana.EmployeeId, OpenedAt = _host.Clock.UtcNow });
        await Assert.ThrowsAsync<DbUpdateException>(() => _host.Db.SaveChangesAsync(_ct));
        _host.Db.ChangeTracker.Clear();
        _host.Db.CashRegisterSessions.Add(new CashRegisterSession { CashRegisterId = _counter2, OpenedByEmployeeId = _rahim.EmployeeId, OpenedAt = _host.Clock.UtcNow });
        await Assert.ThrowsAsync<DbUpdateException>(() => _host.Db.SaveChangesAsync(_ct));
    }

    [Fact]
    public async Task A_login_without_an_employee_record_cannot_open_a_register()
    {
        ActAs(_rahim);
        _host.User.EmployeeId = null;

        Assert.Equal("register.no_employee", (await Registers.OpenAsync(_counter1, 0m, null, _ct)).Errors[0].Code);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10.005)]
    [InlineData(10_000_001)]
    public async Task Impossible_floats_are_refused(double amount)
    {
        ActAs(_rahim);

        Assert.Equal("register.amount", (await Registers.OpenAsync(_counter1, (decimal)amount, null, _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task An_inactive_register_cannot_be_opened()
    {
        await _host.Db.CashRegisters.Where(r => r.Id == _counter1).ExecuteUpdateAsync(s => s.SetProperty(r => r.IsActive, false), _ct);
        ActAs(_rahim);

        Assert.Equal("register.register", (await Registers.OpenAsync(_counter1, 0m, null, _ct)).Errors[0].Code);
        Assert.DoesNotContain(await Registers.RegistersAsync(_ct), r => r.Id == _counter1);
    }

    [Fact]
    public async Task Closing_records_expected_counted_and_the_difference()
    {
        var id = await OpenAsync(_rahim, _counter1, 2000m);
        ActAs(_rahim);

        var result = await Registers.CloseAsync(id, (await SessionAsync(id)).Version, 1950m, "Paid ৳50 for tea", null, _ct);

        Assert.True(result.IsSuccess);
        var session = await SessionAsync(id);
        Assert.Equal((CashRegisterSessionStatus.Closed, 2000m, 1950m, -50m, _rahim.UserId, "Paid ৳50 for tea", (string?)null),
            (session.Status, session.ExpectedCash, session.CountedCash, session.Variance, session.ClosedById, session.ClosingNotes, session.ForceCloseReason));
        Assert.Empty(await _host.Db.Notifications.ToListAsync(_ct)); // ৳50 is within the ৳100 default
        Assert.True((await Registers.OpenAsync(_counter1, 1950m, null, _ct)).IsSuccess); // the next shift can start
    }

    [Fact]
    public async Task A_large_difference_tells_the_managers()
    {
        var id = await OpenAsync(_rahim, _counter1, 2000m);
        ActAs(_rahim);

        Assert.True((await Registers.CloseAsync(id, (await SessionAsync(id)).Version, 1700m, null, null, _ct)).IsSuccess);

        var message = Assert.Single(await _host.Db.Notifications.AsNoTracking().ToListAsync(_ct));
        Assert.Equal((_manager.UserId, NotificationSeverity.Warning, $"/Sales/Register/Sessions/{id}"), (message.UserId, message.Severity, message.Link));
        Assert.Contains("short by ৳300.00", message.Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_variance_threshold_comes_from_settings()
    {
        _host.Db.Settings.Add(new Setting { Key = AppSettings.RegisterVarianceThreshold, Value = "20" });
        await _host.Db.SaveChangesAsync(_ct);
        var id = await OpenAsync(_rahim, _counter1, 1000m);
        ActAs(_rahim);

        Assert.True((await Registers.CloseAsync(id, (await SessionAsync(id)).Version, 1030m, null, null, _ct)).IsSuccess);

        Assert.Contains("over by ৳30.00", Assert.Single(await _host.Db.Notifications.ToListAsync(_ct)).Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_salesperson_can_neither_see_nor_close_my_session()
    {
        var id = await OpenAsync(_rahim, _counter1);
        var version = (await SessionAsync(id)).Version;
        ActAs(_farzana);

        Assert.Null(await Registers.GetAsync(id, _ct));
        Assert.Equal("register.not_found", (await Registers.CloseAsync(id, version, 0m, null, "Because", _ct)).Errors[0].Code);
        Assert.Equal(CashRegisterSessionStatus.Open, (await SessionAsync(id)).Status);
    }

    [Fact]
    public async Task A_manager_force_closes_with_a_reason()
    {
        var id = await OpenAsync(_rahim, _counter1, 1000m);
        var version = (await SessionAsync(id)).Version;
        ActAs(_manager, viewAll: true);

        var withoutReason = await Registers.CloseAsync(id, version, 1000m, null, "  ", _ct);
        var withReason = await Registers.CloseAsync(id, version, 1000m, null, "Shift ended without closing", _ct);

        Assert.Equal("register.reason", withoutReason.Errors[0].Code);
        Assert.True(withReason.IsSuccess);
        var session = await SessionAsync(id);
        Assert.Equal((CashRegisterSessionStatus.Closed, _manager.UserId, "Shift ended without closing", 0m),
            (session.Status, session.ClosedById, session.ForceCloseReason, session.Variance));
        var details = (await Registers.GetAsync(id, _ct))!;
        Assert.Equal(("Rahim Uddin", "Nusrat Jahan", false), (details.OpenedBy, details.ClosedBy, details.IsMine));
    }

    [Fact]
    public async Task Stale_and_repeated_closes_are_refused()
    {
        var id = await OpenAsync(_rahim, _counter1);
        var version = (await SessionAsync(id)).Version;
        ActAs(_rahim);

        Assert.Equal("register.changed", (await Registers.CloseAsync(id, Guid.NewGuid(), 0m, null, null, _ct)).Errors[0].Code);
        Assert.True((await Registers.CloseAsync(id, version, 2000m, null, null, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.Equal("register.closed", (await Registers.CloseAsync(id, (await SessionAsync(id)).Version, 2000m, null, null, _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task Managers_list_all_sessions_with_filters()
    {
        var closed = await OpenAsync(_rahim, _counter1, 500m);
        ActAs(_rahim);
        Assert.True((await Registers.CloseAsync(closed, (await SessionAsync(closed)).Version, 480m, null, null, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        var open = await OpenAsync(_farzana, _counter2);
        ActAs(_manager, viewAll: true);

        var all = await Registers.ListAsync(new RegisterSessionQuery(), _ct);
        var onlyOpen = await Registers.ListAsync(new RegisterSessionQuery(Status: CashRegisterSessionStatus.Open), _ct);

        Assert.Equal(2, all.TotalCount);
        Assert.Equal(-20m, all.Items.Single(r => r.Id == closed).Variance);
        Assert.Equal([open], onlyOpen.Items.Select(r => r.Id));
        Assert.NotNull(await Registers.GetAsync(open, _ct));
    }
}
