using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Finance;

/// <summary>Expenses (FIN-04): recording, drawer cash, voiding and categories.</summary>
public sealed class ExpenseServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _cash;
    private int _bkash;
    private int _rent;
    private (int Employee, string User) _manager;

    public async ValueTask InitializeAsync()
    {
        await _host.RoleSeeder.SeedAsync();
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _cash = await _host.Db.PaymentMethods.Where(m => m.Code == "CASH").Select(m => m.Id).SingleAsync(_ct);
        _bkash = await _host.Db.PaymentMethods.Where(m => m.RequiresReference).Select(m => m.Id).FirstAsync(_ct);
        _rent = await _host.Db.ExpenseCategories.Where(c => c.Name == "Rent").Select(c => c.Id).SingleAsync(_ct);
        var employee = new Employee { EmployeeCode = "EMP-mgr", FullName = "Nusrat Jahan", Designation = "Manager" };
        _host.Db.Employees.Add(employee);
        await _host.Db.SaveChangesAsync(_ct);
        var user = new ApplicationUser { UserName = "manager", Email = "manager@shop.test", FullName = "Nusrat Jahan", IsActive = true, EmployeeId = employee.Id };
        Assert.True((await _host.Users.CreateAsync(user, "Garments2026")).Succeeded);
        _manager = (employee.Id, user.Id);
        ActAs(Roles.Manager);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private ExpenseService Expenses => _host.Scope.ServiceProvider.GetRequiredService<ExpenseService>();

    private CashRegisterService Registers => _host.Scope.ServiceProvider.GetRequiredService<CashRegisterService>();

    private void ActAs(string role)
    {
        _host.User.UserId = _manager.User;
        _host.User.EmployeeId = _manager.Employee;
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(role));
        _host.Db.ChangeTracker.Clear();
    }

    private Task<Guid> VersionAsync(int id) => _host.Db.Expenses.Where(e => e.Id == id).Select(e => e.Version).SingleAsync(_ct);

    [Fact]
    public async Task Expenses_are_validated_numbered_and_listed_with_the_posted_total()
    {
        var today = new DateOnly(2026, 12, 11);
        Assert.Equal("expense.amount", (await Expenses.CreateAsync(new ExpenseRequest(_rent, 0m, today, "Rent", _cash), _ct)).Errors[0].Code);
        Assert.Equal("expense.amount", (await Expenses.CreateAsync(new ExpenseRequest(_rent, 10.005m, today, "Rent", _cash), _ct)).Errors[0].Code);
        Assert.Equal("expense.description", (await Expenses.CreateAsync(new ExpenseRequest(_rent, 10m, today, " ", _cash), _ct)).Errors[0].Code);
        Assert.Equal("expense.date", (await Expenses.CreateAsync(new ExpenseRequest(_rent, 10m, today.AddDays(1), "Rent", _cash), _ct)).Errors[0].Code);
        Assert.Equal("expense.category", (await Expenses.CreateAsync(new ExpenseRequest(999, 10m, today, "Rent", _cash), _ct)).Errors[0].Code);
        Assert.Equal("expense.reference", (await Expenses.CreateAsync(new ExpenseRequest(_rent, 10m, today, "Rent", _bkash), _ct)).Errors[0].Code);
        Assert.Equal("expense.drawer", (await Expenses.CreateAsync(new ExpenseRequest(_rent, 10m, today, "Rent", _bkash, "TX1", FromDrawer: true), _ct)).Errors[0].Code);
        Assert.Equal("expense.drawer", (await Expenses.CreateAsync(new ExpenseRequest(_rent, 10m, today, "Rent", _cash, FromDrawer: true), _ct)).Errors[0].Code);

        var rent = await Expenses.CreateAsync(new ExpenseRequest(_rent, 25_000m, today.AddDays(-10), "December shop rent", _bkash, "8N7X2Q"), _ct);
        var tea = await Expenses.CreateAsync(new ExpenseRequest(_rent + 1, 120.50m, null, "Tea for staff", _cash), _ct);
        Assert.True(rent.IsSuccess && tea.IsSuccess);
        var details = (await Expenses.GetAsync(rent.Value, _ct))!;
        Assert.StartsWith("EXP-2026-", details.ExpenseNumber, StringComparison.Ordinal);
        Assert.Equal((ExpenseStatus.Posted, (string?)null, true), (details.Status, details.RegisterName, details.CanVoid));

        var all = await Expenses.ListAsync(new ExpenseQuery(), _ct);
        Assert.Equal((2, 25_120.50m), (all.Rows.TotalCount, all.PostedTotal));
        Assert.Equal(today, all.Rows.Items[0].ExpenseDate); // newest first; a missing date means today
        var rentOnly = await Expenses.ListAsync(new ExpenseQuery(CategoryId: _rent), _ct);
        Assert.Equal(25_000m, rentOnly.PostedTotal);
        Assert.Equal(1, (await Expenses.ListAsync(new ExpenseQuery(From: today), _ct)).Rows.TotalCount);
    }

    [Fact]
    public async Task Drawer_cash_lowers_expected_cash_until_voided_while_the_session_is_open()
    {
        var register = await _host.Db.CashRegisters.OrderBy(r => r.Name).Select(r => r.Id).FirstAsync(_ct);
        Assert.True((await Registers.OpenAsync(register, 1000m, null, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.NotNull((await Expenses.GetFormAsync(_ct))!.OpenRegister);

        Assert.Equal("expense.drawer", (await Expenses.CreateAsync(new ExpenseRequest(_rent, 1500m, null, "Too much", _cash, FromDrawer: true), _ct)).Errors[0].Code);
        var tea = (await Expenses.CreateAsync(new ExpenseRequest(_rent, 300m, null, "Tea and snacks", _cash, FromDrawer: true), _ct)).Value;
        var bags = (await Expenses.CreateAsync(new ExpenseRequest(_rent, 200m, null, "Carry bags", _cash, FromDrawer: true), _ct)).Value;
        _host.Db.ChangeTracker.Clear();
        var session = (await Registers.MyOpenSessionAsync(_ct))!;
        Assert.Equal((500m, 500m), (session.Cash.Expenses, session.Cash.ExpectedCash));

        Assert.Equal("expense.void_reason", (await Expenses.VoidAsync(tea, await VersionAsync(tea), " ", _ct)).Errors[0].Code);
        Assert.Equal("expense.changed", (await Expenses.VoidAsync(tea, Guid.NewGuid(), "Typed twice", _ct)).Errors[0].Code);
        Assert.True((await Expenses.VoidAsync(tea, await VersionAsync(tea), "Typed twice", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.Equal(800m, (await Registers.MyOpenSessionAsync(_ct))!.Cash.ExpectedCash);
        Assert.Equal("expense.voided", (await Expenses.VoidAsync(tea, await VersionAsync(tea), "Again", _ct)).Errors[0].Code);

        // Once the drawer has been counted, voiding doesn't rewrite that session's cash.
        var sessionId = session.Id;
        var version = await _host.Db.CashRegisterSessions.Where(s => s.Id == sessionId).Select(s => s.Version).SingleAsync(_ct);
        Assert.True((await Registers.CloseAsync(sessionId, version, 800m, null, null, _ct)).IsSuccess);
        _host.Clock.UtcNow = _host.Clock.UtcNow.AddMinutes(5);
        _host.Db.ChangeTracker.Clear();
        Assert.True((await Expenses.VoidAsync(bags, await VersionAsync(bags), "Paid by the landlord", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.Equal(800m, (await Registers.GetAsync(sessionId, _ct))!.Cash.ExpectedCash);
    }

    [Fact]
    public async Task Only_managers_record_and_void_while_admins_can_read()
    {
        var id = (await Expenses.CreateAsync(new ExpenseRequest(_rent, 500m, null, "Electric bill", _cash), _ct)).Value;

        ActAs(Roles.Admin);
        Assert.Equal(ExpenseErrors.Forbidden, (await Expenses.CreateAsync(new ExpenseRequest(_rent, 1m, null, "x", _cash), _ct)).Errors[0].Code);
        Assert.Equal(ExpenseErrors.Forbidden, (await Expenses.VoidAsync(id, await VersionAsync(id), "x", _ct)).Errors[0].Code);
        Assert.Null(await Expenses.GetFormAsync(_ct));
        Assert.False((await Expenses.GetAsync(id, _ct))!.CanVoid);
        Assert.Equal(500m, (await Expenses.ListAsync(new ExpenseQuery(), _ct)).PostedTotal);

        ActAs(Roles.InventoryOfficer);
        Assert.Null(await Expenses.GetAsync(id, _ct));
        Assert.Equal(0, (await Expenses.ListAsync(new ExpenseQuery(), _ct)).Rows.TotalCount);
    }

    [Fact]
    public async Task Categories_are_added_renamed_and_switched_off_but_names_stay_unique()
    {
        Assert.Equal("expense.category_name", (await Expenses.SaveCategoryAsync(null, "rent", true, _ct)).Errors[0].Code);
        var internet = await Expenses.SaveCategoryAsync(null, "Internet", true, _ct);
        Assert.True(internet.IsSuccess);
        Assert.True((await Expenses.SaveCategoryAsync(internet.Value, "Internet and phone", false, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var row = (await Expenses.ListCategoriesAsync(_ct)).Single(c => c.Id == internet.Value);
        Assert.Equal(("Internet and phone", false), (row.Name, row.IsActive));
        Assert.DoesNotContain((await Expenses.GetFormAsync(_ct))!.Categories, c => c.Id == internet.Value);
        Assert.Equal("expense.category", (await Expenses.CreateAsync(new ExpenseRequest(internet.Value, 10m, null, "Wi-Fi", _cash), _ct)).Errors[0].Code);
    }
}
