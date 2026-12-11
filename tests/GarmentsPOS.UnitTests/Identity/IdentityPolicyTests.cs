using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.Infrastructure.Persistence;
using GarmentsPOS.UnitTests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Identity;

public sealed class IdentityPolicyTests : IAsyncLifetime
{
    private const string StrongPassword = "Garments2026";
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Role_seeder_creates_the_five_roles_and_is_idempotent()
    {
        await _host.RoleSeeder.SeedAsync();
        await _host.RoleSeeder.SeedAsync();

        var names = await _host.Db.Roles.Select(r => r.Name).OrderBy(n => n).ToListAsync(_ct);
        Assert.Equal(Roles.All.Order(StringComparer.Ordinal), names);
    }

    [Theory]
    [InlineData("short1A")]       // too short
    [InlineData("alllowercase1")] // no upper case
    [InlineData("ALLUPPERCASE1")] // no lower case
    [InlineData("NoDigitsHere")]  // no digit
    [InlineData("Aa1Aa1Aa1")]     // fewer than 4 unique characters
    public async Task Weak_passwords_are_rejected(string password)
    {
        var result = await _host.Users.CreateAsync(NewUser("weak@shop.test"), password);

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task A_strong_password_is_accepted()
    {
        var result = await _host.Users.CreateAsync(NewUser("strong@shop.test"), StrongPassword);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
    }

    [Fact]
    public async Task Email_addresses_must_be_unique()
    {
        await CreateAsync("same@shop.test");

        var result = await _host.Users.CreateAsync(NewUser("same@shop.test", userName: "other"), StrongPassword);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, e => e.Code == nameof(IdentityErrorDescriber.DuplicateEmail));
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        var user = await CreateAsync("cashier@shop.test");

        SignInResult last = SignInResult.Failed;
        for (var i = 0; i < IdentitySetup.MaxFailedAccessAttempts; i++)
        {
            last = await _host.SignIn.CheckPasswordSignInAsync(user, "Wrong-Password1", lockoutOnFailure: true);
        }

        Assert.True(last.IsLockedOut);
        Assert.True(await _host.Users.IsLockedOutAsync(user));

        // Even the correct password is refused while locked out.
        Assert.True((await _host.SignIn.CheckPasswordSignInAsync(user, StrongPassword, lockoutOnFailure: true)).IsLockedOut);
    }

    [Fact]
    public async Task Deactivated_users_cannot_sign_in()
    {
        var user = await CreateAsync("former@shop.test");
        Assert.True((await _host.SignIn.CheckPasswordSignInAsync(user, StrongPassword, lockoutOnFailure: false)).Succeeded);

        user.IsActive = false;
        await _host.Users.UpdateAsync(user);

        var result = await _host.SignIn.CheckPasswordSignInAsync(user, StrongPassword, lockoutOnFailure: false);
        Assert.True(result.IsNotAllowed);
    }

    [Fact]
    public async Task Deactivating_a_user_invalidates_an_existing_session()
    {
        var user = await CreateAsync("session@shop.test");
        var principal = await _host.SignIn.CreateUserPrincipalAsync(user);
        Assert.NotNull(await _host.SignIn.ValidateSecurityStampAsync(principal));

        user.IsActive = false;
        await _host.Users.UpdateAsync(user);

        Assert.Null(await _host.SignIn.ValidateSecurityStampAsync(principal));
    }

    [Fact]
    public async Task A_login_cannot_belong_to_both_an_employee_and_a_supplier()
    {
        var employee = await AddEmployeeAsync("EMP-001");
        var supplier = new Supplier { SupplierCode = "SUP-001", SupplierName = "Dhaka Textiles" };
        _host.Db.Suppliers.Add(supplier);
        await _host.Db.SaveChangesAsync(_ct);

        var user = NewUser("both@shop.test");
        user.EmployeeId = employee.Id;
        user.SupplierId = supplier.Id;

        await Assert.ThrowsAsync<DbUpdateException>(() => _host.Users.CreateAsync(user, StrongPassword));
    }

    [Fact]
    public async Task An_employee_can_have_only_one_login()
    {
        var employee = await AddEmployeeAsync("EMP-002");
        var first = NewUser("first@shop.test");
        first.EmployeeId = employee.Id;
        Assert.True((await _host.Users.CreateAsync(first, StrongPassword)).Succeeded);

        var second = NewUser("second@shop.test");
        second.EmployeeId = employee.Id;

        await Assert.ThrowsAsync<DbUpdateException>(() => _host.Users.CreateAsync(second, StrongPassword));
    }

    [Fact]
    public async Task Creating_a_user_is_audited_without_exposing_secrets()
    {
        await CreateAsync("audited@shop.test");

        var log = await _host.Db.AuditLogs.SingleAsync(l => l.EntityName == nameof(ApplicationUser), _ct);
        Assert.Equal(AuditAction.Create, log.Action);
        Assert.Equal("admin-1", log.UserId);
        Assert.Contains("\"PasswordHash\":\"[redacted]\"", log.NewValues, StringComparison.Ordinal);
        Assert.DoesNotContain("SecurityStamp", log.NewValues, StringComparison.Ordinal);
        Assert.DoesNotContain("AQAAAA", log.NewValues, StringComparison.Ordinal); // Identity v3 hash prefix
    }

    [Fact]
    public async Task Password_changes_are_audited_with_redacted_values()
    {
        var user = await CreateAsync("changer@shop.test");

        var result = await _host.Users.ChangePasswordAsync(user, StrongPassword, "NewPassword2027");
        Assert.True(result.Succeeded);

        var log = await _host.Db.AuditLogs
            .Where(l => l.EntityName == nameof(ApplicationUser) && l.Action == AuditAction.Update)
            .SingleAsync(_ct);
        Assert.Equal("""{"PasswordHash":"[redacted]"}""", log.OldValues);
        Assert.Equal("""{"PasswordHash":"[redacted]"}""", log.NewValues);
    }

    [Fact]
    public async Task Sign_in_bookkeeping_is_not_audited()
    {
        var user = await CreateAsync("busy@shop.test");

        user.LastLoginAt = _host.Clock.UtcNow;
        await _host.Users.UpdateAsync(user);
        await _host.Users.AccessFailedAsync(user);

        Assert.Equal(1, await _host.Db.AuditLogs.CountAsync(l => l.EntityName == nameof(ApplicationUser), _ct));
        await using var scope = _host.NewScope();
        var reloaded = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.SingleAsync(_ct);
        Assert.Null(reloaded.UpdatedAt);
    }

    private static ApplicationUser NewUser(string email, string? userName = null) =>
        new() { UserName = userName ?? email, Email = email, FullName = "Test User" };

    private async Task<ApplicationUser> CreateAsync(string email)
    {
        var user = NewUser(email);
        var result = await _host.Users.CreateAsync(user, StrongPassword);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
        return user;
    }

    private async Task<Employee> AddEmployeeAsync(string code)
    {
        var employee = new Employee
        {
            EmployeeCode = code,
            FullName = "Rahim Uddin",
            Designation = "Cashier",
            JoiningDate = new DateOnly(2026, 1, 1),
        };
        _host.Db.Employees.Add(employee);
        await _host.Db.SaveChangesAsync(_ct);
        return employee;
    }
}
