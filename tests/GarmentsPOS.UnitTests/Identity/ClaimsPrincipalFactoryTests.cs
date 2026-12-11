using System.Security.Claims;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.UnitTests.Support;

namespace GarmentsPOS.UnitTests.Identity;

public sealed class ClaimsPrincipalFactoryTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();

    public async ValueTask InitializeAsync() => await _host.RoleSeeder.SeedAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Staff_principal_carries_role_permissions_and_employee_link()
    {
        var employee = new Employee { EmployeeCode = "EMP-010", FullName = "Nusrat Jahan", Designation = "Store Manager", JoiningDate = new DateOnly(2025, 6, 1) };
        _host.Db.Employees.Add(employee);
        await _host.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var user = await CreateUserAsync("manager@shop.test", Roles.Manager, u => u.EmployeeId = employee.Id);

        var principal = await _host.SignIn.CreateUserPrincipalAsync(user);

        Assert.True(principal.IsInRole(Roles.Manager));
        Assert.Equal("Test User", principal.FindFirstValue(AppClaimTypes.FullName));
        Assert.Equal(employee.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), principal.FindFirstValue(AppClaimTypes.EmployeeId));
        Assert.Null(principal.FindFirst(AppClaimTypes.SupplierId));
        Assert.Equal(
            RolePermissionMap.For(Roles.Manager).Order(StringComparer.Ordinal),
            principal.FindAll(AppClaimTypes.Permission).Select(c => c.Value).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Supplier_principal_carries_supplier_link_and_only_portal_permissions()
    {
        var supplier = new Supplier { SupplierCode = "SUP-010", SupplierName = "Narayanganj Denim" };
        _host.Db.Suppliers.Add(supplier);
        await _host.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var user = await CreateUserAsync("portal@supplier.test", Roles.Supplier, u => u.SupplierId = supplier.Id);

        var principal = await _host.SignIn.CreateUserPrincipalAsync(user);

        Assert.Equal(supplier.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), principal.FindFirstValue(AppClaimTypes.SupplierId));
        Assert.Null(principal.FindFirst(AppClaimTypes.EmployeeId));
        Assert.Equal(
            RolePermissionMap.For(Roles.Supplier).Order(StringComparer.Ordinal),
            principal.FindAll(AppClaimTypes.Permission).Select(c => c.Value).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Forced_password_change_is_flagged_in_the_principal()
    {
        var user = await CreateUserAsync("new@shop.test", Roles.SalesEmployee, u => u.MustChangePassword = true);

        var principal = await _host.SignIn.CreateUserPrincipalAsync(user);

        Assert.Equal("true", principal.FindFirstValue(AppClaimTypes.MustChangePassword));
    }

    [Fact]
    public async Task A_user_without_roles_has_no_permissions()
    {
        var user = await CreateUserAsync("nobody@shop.test", role: null);

        var principal = await _host.SignIn.CreateUserPrincipalAsync(user);

        Assert.Empty(principal.FindAll(AppClaimTypes.Permission));
    }

    private async Task<ApplicationUser> CreateUserAsync(string email, string? role, Action<ApplicationUser>? configure = null)
    {
        var user = new ApplicationUser { UserName = email, Email = email, FullName = "Test User" };
        configure?.Invoke(user);
        Assert.True((await _host.Users.CreateAsync(user, "Garments2026")).Succeeded);
        if (role is not null)
        {
            Assert.True((await _host.Users.AddToRoleAsync(user, role)).Succeeded);
        }

        return user;
    }
}
