using GarmentsPOS.Infrastructure.Seeding;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.UnitTests.Seeding;

public sealed class DevelopmentDataSeederTests : IAsyncLifetime
{
    private const string Password = "GarmentsDev2026";
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _host.RoleSeeder.SeedAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Seeding_twice_creates_each_record_once()
    {
        await _host.DevelopmentSeeder.SeedAsync(Password, _ct);
        await _host.DevelopmentSeeder.SeedAsync(Password, _ct);

        Assert.Equal(DevelopmentDataSeeder.Accounts.Count, await _host.Db.Users.CountAsync(_ct));
        Assert.Equal(5, await _host.Db.Employees.CountAsync(_ct));
        Assert.Equal(2, await _host.Db.Suppliers.CountAsync(_ct));
    }

    [Fact]
    public async Task Every_role_has_a_demo_account_that_can_sign_in()
    {
        await _host.DevelopmentSeeder.SeedAsync(Password, _ct);

        foreach (var account in DevelopmentDataSeeder.Accounts)
        {
            var user = await _host.Users.FindByNameAsync(account.UserName);
            Assert.NotNull(user);
            Assert.True((await _host.SignIn.CheckPasswordSignInAsync(user, Password, lockoutOnFailure: false)).Succeeded, account.UserName);
            Assert.True(await _host.Users.IsInRoleAsync(user, account.Role), account.UserName);
        }

        Assert.Equal(
            GarmentsPOS.Application.Security.Roles.All.Order(StringComparer.Ordinal),
            DevelopmentDataSeeder.Accounts.Select(a => a.Role).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Existing_accounts_keep_their_changed_password()
    {
        await _host.DevelopmentSeeder.SeedAsync(Password, _ct);
        var admin = (await _host.Users.FindByNameAsync("admin"))!;
        Assert.True((await _host.Users.ChangePasswordAsync(admin, Password, "MyOwnPassword9")).Succeeded);

        await _host.DevelopmentSeeder.SeedAsync(Password, _ct);

        Assert.True(await _host.Users.CheckPasswordAsync((await _host.Users.FindByNameAsync("admin"))!, "MyOwnPassword9"));
    }

    [Fact]
    public async Task A_blank_password_is_refused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _host.DevelopmentSeeder.SeedAsync(" ", _ct));
    }
}
