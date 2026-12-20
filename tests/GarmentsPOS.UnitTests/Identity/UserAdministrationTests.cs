using GarmentsPOS.Application.Features.Accounts;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Identity;

/// <summary>Login administration (PPL-04): who may do it, linking rules, self and last-admin protection, resets.</summary>
public sealed class UserAdministrationTests : IAsyncLifetime
{
    private const string Temp = "Welcome-2026";
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _employee;
    private int _supplier;

    public async ValueTask InitializeAsync()
    {
        await _host.RoleSeeder.SeedAsync();
        _host.User.Permissions.UnionWith([Permissions.Administration.UsersView, Permissions.Administration.UsersManage]);
        _employee = await EmployeeAsync("EMP-0001", "Farzana Akter");
        var supplier = new Supplier { SupplierCode = "SUP-0001", SupplierName = "Dhaka Fabrics" };
        _host.Db.Suppliers.Add(supplier);
        await _host.Db.SaveChangesAsync(_ct);
        _supplier = supplier.Id;
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private IUserAdministration Users => _host.Scope.ServiceProvider.GetRequiredService<IUserAdministration>();

    private async Task<int> EmployeeAsync(string code, string name, EmploymentStatus status = EmploymentStatus.Active)
    {
        var employee = new Employee { EmployeeCode = code, FullName = name, Designation = "Sales associate", JoiningDate = new DateOnly(2025, 1, 1), EmploymentStatus = status };
        _host.Db.Employees.Add(employee);
        await _host.Db.SaveChangesAsync(_ct);
        return employee.Id;
    }

    private static NewUserInput Sales(int employeeId, string userName = "farzana") => new()
    {
        UserName = userName, FullName = "Farzana Akter", Email = userName + "@shop.test", Role = Roles.SalesEmployee, EmployeeId = employeeId, TemporaryPassword = Temp,
    };

    private async Task<string> CreateAsync(NewUserInput input)
    {
        var result = await Users.CreateAsync(input, _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        return result.Value;
    }

    private async Task<string> AdminAsync(string userName) =>
        await CreateAsync(new NewUserInput { UserName = userName, FullName = "Admin " + userName, Email = userName + "@shop.test", Role = Roles.Admin, TemporaryPassword = Temp });

    private Task<ApplicationUser> UserAsync(string id) => _host.Db.Users.AsNoTracking().SingleAsync(u => u.Id == id, _ct);

    private async Task<string> StampAsync(string id) => (await UserAsync(id)).ConcurrencyStamp!;

    [Fact]
    public async Task A_new_login_gets_its_role_link_and_a_temporary_password()
    {
        var id = await CreateAsync(Sales(_employee));

        var user = await UserAsync(id);
        Assert.Equal((_employee, true, true, "farzana@shop.test"), (user.EmployeeId, user.MustChangePassword, user.IsActive, user.Email));
        var tracked = await _host.Users.FindByIdAsync(id);
        Assert.Equal([Roles.SalesEmployee], await _host.Users.GetRolesAsync(tracked!));
        Assert.True(await _host.Users.CheckPasswordAsync(tracked!, Temp));

        var details = (await Users.GetAsync(id, _ct))!;
        Assert.Equal((Roles.SalesEmployee, "Farzana Akter (EMP-0001)"), (details.Role, details.EmployeeName));
        Assert.Equal("Farzana Akter (EMP-0001)", Assert.Single((await Users.ListAsync(new UserQuery(Role: Roles.SalesEmployee), _ct)).Items).LinkedTo);
    }

    [Fact]
    public async Task Links_must_fit_the_role()
    {
        Assert.Equal("user.employee", (await Users.CreateAsync(Sales(_employee) with { EmployeeId = null }, _ct)).Errors[0].Code);
        Assert.Equal("user.supplier", (await Users.CreateAsync(Sales(_employee) with { Role = Roles.Supplier }, _ct)).Errors[0].Code);
        Assert.Equal("user.role", (await Users.CreateAsync(Sales(_employee) with { Role = "SuperUser" }, _ct)).Errors[0].Code);

        var portal = await CreateAsync(Sales(_employee, "dfportal") with { Role = Roles.Supplier, SupplierId = _supplier });
        Assert.Equal((null, _supplier), ((await UserAsync(portal)).EmployeeId, (await UserAsync(portal)).SupplierId)); // the employee link is dropped
        await AdminAsync("owner"); // an administrator needs no employee
    }

    [Fact]
    public async Task Each_current_employee_has_at_most_one_login()
    {
        await CreateAsync(Sales(_employee));
        Assert.Equal("user.employee_taken", (await Users.CreateAsync(Sales(_employee, "second"), _ct)).Errors[0].Code);

        var left = await EmployeeAsync("EMP-0002", "Gone", EmploymentStatus.Resigned);
        Assert.Equal("user.employee", (await Users.CreateAsync(Sales(left, "gone"), _ct)).Errors[0].Code);
        Assert.DoesNotContain((await Users.OptionsAsync(null, _ct)).Employees, e => e.Id == left || e.Id == _employee);
    }

    [Fact]
    public async Task Weak_passwords_duplicate_names_and_bad_user_names_create_nothing()
    {
        Assert.StartsWith("user.Password", (await Users.CreateAsync(Sales(_employee) with { TemporaryPassword = "short" }, _ct)).Errors[0].Code, StringComparison.Ordinal);
        Assert.Equal("user.username", (await Users.CreateAsync(Sales(_employee) with { UserName = "a b" }, _ct)).Errors[0].Code);
        Assert.Empty(await _host.Db.Users.ToListAsync(_ct));

        await CreateAsync(Sales(_employee));
        var other = await EmployeeAsync("EMP-0003", "Rahim");
        Assert.Equal("That user name is already taken.", (await Users.CreateAsync(Sales(other), _ct)).Errors[0].Message);
        Assert.Equal("Another login already uses that email address.", (await Users.CreateAsync(Sales(other, "rahim") with { Email = "farzana@shop.test" }, _ct)).Errors[0].Message);
    }

    [Fact]
    public async Task Without_the_users_permissions_nothing_is_shown_or_changed()
    {
        var id = await CreateAsync(Sales(_employee));
        _host.User.Permissions.Clear();

        Assert.Empty((await Users.ListAsync(new UserQuery(), _ct)).Items);
        Assert.Null(await Users.GetAsync(id, _ct));
        Assert.Equal("user.not_allowed", (await Users.CreateAsync(Sales(_employee, "x"), _ct)).Errors[0].Code);
        Assert.Equal("user.not_allowed", (await Users.SetActiveAsync(id, false, await StampAsync(id), _ct)).Errors[0].Code);
        Assert.Equal("user.not_allowed", (await Users.ResetPasswordAsync(id, Temp, await StampAsync(id), _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task Changing_a_role_renews_the_security_stamp_and_stale_edits_are_refused()
    {
        var id = await CreateAsync(Sales(_employee));
        var before = await UserAsync(id);

        var result = await Users.UpdateAsync(id, new EditUserInput
        {
            FullName = "Farzana A.", Email = "farzana@shop.test", Role = Roles.InventoryOfficer, EmployeeId = _employee, ConcurrencyStamp = before.ConcurrencyStamp!,
        }, _ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        var after = await UserAsync(id);
        Assert.NotEqual(before.SecurityStamp, after.SecurityStamp);
        Assert.Equal("Farzana A.", after.FullName);
        Assert.Equal([Roles.InventoryOfficer], await _host.Users.GetRolesAsync((await _host.Users.FindByIdAsync(id))!));

        var stale = await Users.UpdateAsync(id, new EditUserInput { FullName = "X", Email = "farzana@shop.test", Role = Roles.SalesEmployee, EmployeeId = _employee, ConcurrencyStamp = before.ConcurrencyStamp! }, _ct);
        Assert.Equal("user.stale", stale.Errors[0].Code);
    }

    [Fact]
    public async Task Administrators_cannot_change_their_own_role_or_deactivate_themselves()
    {
        var me = await AdminAsync("myself");
        await AdminAsync("other");
        _host.User.UserId = me;

        var demote = await Users.UpdateAsync(me, new EditUserInput { FullName = "Admin myself", Email = "myself@shop.test", Role = Roles.Manager, EmployeeId = _employee, ConcurrencyStamp = await StampAsync(me) }, _ct);
        Assert.Equal("user.own_role", demote.Errors[0].Code);
        Assert.Equal("user.own_account", (await Users.SetActiveAsync(me, false, await StampAsync(me), _ct)).Errors[0].Code);
        Assert.Equal("user.own_password", (await Users.ResetPasswordAsync(me, "Another-2026", await StampAsync(me), _ct)).Errors[0].Code);
        Assert.True((await Users.GetAsync(me, _ct))!.IsCurrentUser);
    }

    [Fact]
    public async Task The_last_active_administrator_is_protected()
    {
        var only = await AdminAsync("only");

        Assert.Equal("user.last_admin", (await Users.SetActiveAsync(only, false, await StampAsync(only), _ct)).Errors[0].Code);
        var demote = await Users.UpdateAsync(only, new EditUserInput { FullName = "Admin only", Email = "only@shop.test", Role = Roles.Manager, EmployeeId = _employee, ConcurrencyStamp = await StampAsync(only) }, _ct);
        Assert.Equal("user.last_admin", demote.Errors[0].Code);

        await AdminAsync("second");
        Assert.True((await Users.SetActiveAsync(only, false, await StampAsync(only), _ct)).IsSuccess);
        Assert.False((await UserAsync(only)).IsActive);
    }

    [Fact]
    public async Task Deactivating_a_login_ends_its_sessions()
    {
        var id = await CreateAsync(Sales(_employee));
        var user = (await _host.Users.FindByIdAsync(id))!;
        var principal = await _host.SignIn.CreateUserPrincipalAsync(user);
        Assert.NotNull(await _host.SignIn.ValidateSecurityStampAsync(principal));

        Assert.True((await Users.SetActiveAsync(id, false, await StampAsync(id), _ct)).IsSuccess);

        Assert.Null(await _host.SignIn.ValidateSecurityStampAsync(principal));
        Assert.True((await Users.SetActiveAsync(id, true, await StampAsync(id), _ct)).IsSuccess);
        Assert.True((await UserAsync(id)).IsActive);
    }

    [Fact]
    public async Task Resetting_a_password_sets_a_temporary_one_ends_sessions_and_clears_the_lockout()
    {
        var id = await CreateAsync(Sales(_employee));
        var user = (await _host.Users.FindByIdAsync(id))!;
        var principal = await _host.SignIn.CreateUserPrincipalAsync(user);
        await _host.Users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(10));
        Assert.True((await Users.GetAsync(id, _ct))!.LockedOut);

        Assert.Equal("user.password", (await Users.ResetPasswordAsync(id, "", await StampAsync(id), _ct)).Errors[0].Code);
        var result = await Users.ResetPasswordAsync(id, "Fresh-Start-9", await StampAsync(id), _ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        var reloaded = (await _host.Users.FindByIdAsync(id))!;
        Assert.True(await _host.Users.CheckPasswordAsync(reloaded, "Fresh-Start-9"));
        Assert.False(await _host.Users.CheckPasswordAsync(reloaded, Temp));
        Assert.True(reloaded.MustChangePassword);
        Assert.False(await _host.Users.IsLockedOutAsync(reloaded));
        Assert.Null(await _host.SignIn.ValidateSecurityStampAsync(principal));
        Assert.Equal(id, (await _host.Db.UserActivityLogs.AsNoTracking().SingleAsync(l => l.Activity == UserActivity.PasswordReset, _ct)).UserId);
    }

    [Fact]
    public async Task Unlocking_lifts_a_lockout()
    {
        var id = await CreateAsync(Sales(_employee));
        await _host.Users.SetLockoutEndDateAsync((await _host.Users.FindByIdAsync(id))!, DateTimeOffset.UtcNow.AddMinutes(10));

        Assert.True((await Users.UnlockAsync(id, _ct)).IsSuccess);

        Assert.False((await Users.GetAsync(id, _ct))!.LockedOut);
    }
}
