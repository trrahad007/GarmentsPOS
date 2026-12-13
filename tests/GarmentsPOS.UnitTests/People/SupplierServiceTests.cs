using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.UnitTests.People;

public sealed class SupplierServiceTests : IAsyncLifetime
{
    private const string Password = "Supplier-Pass1";
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private SupplierService Suppliers => _host.Suppliers;

    private static SupplierInput Input(string name = "Dhaka Fabrics", string? code = null) => new()
    {
        Code = code, Name = name, CompanyName = "Dhaka Fabrics Ltd.", ContactPerson = "Shahidul Islam",
        Phone = "  01712-345678 ", Email = "Orders@DhakaFabrics.example", Address = "Tejgaon, Dhaka", PaymentTermsDays = 30,
    };

    private async Task<int> CreateAsync(string name = "Dhaka Fabrics", string? code = null)
    {
        var result = await Suppliers.SaveAsync(null, Input(name, code), _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        return result.Value;
    }

    private async Task<ApplicationUser> PortalUserAsync(int supplierId, string userName)
    {
        var user = new ApplicationUser { UserName = userName, Email = userName + "@supplier.test", FullName = "Portal " + userName, SupplierId = supplierId };
        var result = await _host.Users.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
        return user;
    }

    [Fact]
    public async Task New_suppliers_get_the_next_code_and_clean_values()
    {
        var first = await CreateAsync();
        var second = await CreateAsync("Chattogram Knitwear");

        var supplier = await _host.Db.Suppliers.AsNoTracking().SingleAsync(s => s.Id == first, _ct);
        Assert.Equal("SUP-0001", supplier.SupplierCode);
        Assert.Equal("SUP-0002", await _host.Db.Suppliers.Where(s => s.Id == second).Select(s => s.SupplierCode).SingleAsync(_ct));
        Assert.Equal("01712-345678", supplier.Phone);
        Assert.Equal("orders@dhakafabrics.example", supplier.Email);
        Assert.Equal("SUP-0003", await Suppliers.NextCodeAsync(_ct));
    }

    [Fact]
    public async Task Codes_are_never_reused_and_stay_fixed()
    {
        var id = await CreateAsync(code: "sup-0040");
        Assert.True((await Suppliers.DeleteAsync(id, _ct)).IsSuccess);

        var again = await Suppliers.SaveAsync(null, Input("Another", "SUP-0040"), _ct);
        Assert.Equal("supplier.code_taken", Assert.Single(again.Errors).Code);
        Assert.Equal("SUP-0041", await Suppliers.NextCodeAsync(_ct)); // removed suppliers still count

        var other = await CreateAsync("Kept");
        Assert.True((await Suppliers.SaveAsync(other, Input("Kept", "CHANGED"), _ct)).IsSuccess);
        Assert.Equal("SUP-0041", await _host.Db.Suppliers.Where(s => s.Id == other).Select(s => s.SupplierCode).SingleAsync(_ct));
    }

    [Theory]
    [InlineData("", null, null, 30, "supplier.name")]
    [InlineData("Ok", "12ab", null, 30, "supplier.phone")]
    [InlineData("Ok", "123", null, 30, "supplier.phone")]
    [InlineData("Ok", "+880 1712+345678", null, 30, "supplier.phone")]
    [InlineData("Ok", null, "not-an-email", 30, "supplier.email")]
    [InlineData("Ok", null, "a@localhost", 30, "supplier.email")]
    [InlineData("Ok", null, null, -1, "supplier.terms")]
    [InlineData("Ok", null, null, 366, "supplier.terms")]
    public async Task Invalid_suppliers_are_refused(string name, string? phone, string? email, int terms, string error)
    {
        var result = await Suppliers.SaveAsync(null, new SupplierInput { Name = name, Phone = phone, Email = email, PaymentTermsDays = terms }, _ct);

        Assert.Equal(error, Assert.Single(result.Errors).Code);
    }

    [Theory]
    [InlineData("01712-345678")]
    [InlineData("+880 1712 345678")]
    [InlineData("(02) 9123456")]
    public void Common_phone_formats_are_accepted(string phone) => Assert.True(SupplierService.IsValidPhone(phone));

    [Fact]
    public async Task Names_are_unique_among_current_suppliers()
    {
        await CreateAsync();

        var duplicate = await Suppliers.SaveAsync(null, Input("dhaka fabrics"), _ct);

        Assert.Equal("supplier.name_taken", Assert.Single(duplicate.Errors).Code);
    }

    [Fact]
    public async Task Search_and_status_filters_and_portal_login_counts()
    {
        var dhaka = await CreateAsync();
        var ctg = await CreateAsync("Chattogram Knitwear");
        await Suppliers.SetActiveAsync(ctg, false, _ct);
        await PortalUserAsync(dhaka, "dhaka1");
        await PortalUserAsync(dhaka, "dhaka2");

        var all = await Suppliers.ListAsync(new SupplierQuery(), _ct);
        Assert.Equal(["Chattogram Knitwear", "Dhaka Fabrics"], all.Items.Select(s => s.Name));
        Assert.Equal(2, all.Items.Single(s => s.Id == dhaka).PortalAccounts);
        Assert.Equal("Dhaka Fabrics", Assert.Single((await Suppliers.ListAsync(new SupplierQuery(Status: ActiveFilter.Active), _ct)).Items).Name);
        Assert.Equal("Chattogram Knitwear", Assert.Single((await Suppliers.ListAsync(new SupplierQuery(Status: ActiveFilter.Inactive), _ct)).Items).Name);
        Assert.Single((await Suppliers.ListAsync(new SupplierQuery("345678"), _ct)).Items, s => s.Id == dhaka);
        Assert.Single((await Suppliers.ListAsync(new SupplierQuery("SUP-0002"), _ct)).Items);

        var details = (await Suppliers.GetDetailsAsync(dhaka, _ct))!;
        Assert.Equal(["Portal dhaka1", "Portal dhaka2"], details.PortalAccounts.Select(a => a.FullName));
    }

    [Fact]
    public async Task A_supplier_with_portal_logins_cannot_be_removed()
    {
        var id = await CreateAsync();
        await PortalUserAsync(id, "keeper");

        var result = await Suppliers.DeleteAsync(id, _ct);

        Assert.Equal("supplier.has_logins", Assert.Single(result.Errors).Code);
        Assert.True(await _host.Db.Suppliers.AnyAsync(s => s.Id == id, _ct));
    }

    [Fact]
    public async Task Deactivating_a_supplier_locks_out_its_portal_logins_and_ends_their_sessions()
    {
        var id = await CreateAsync();
        var user = await PortalUserAsync(id, "portal");
        var principal = await _host.SignIn.CreateUserPrincipalAsync(user);
        Assert.True((await _host.SignIn.CheckPasswordSignInAsync(user, Password, lockoutOnFailure: false)).Succeeded);
        Assert.NotNull(await _host.SignIn.ValidateSecurityStampAsync(principal));

        await Suppliers.SetActiveAsync(id, false, _ct);

        Assert.True((await _host.SignIn.CheckPasswordSignInAsync(user, Password, lockoutOnFailure: false)).IsNotAllowed);
        Assert.Null(await _host.SignIn.ValidateSecurityStampAsync(principal));

        await Suppliers.SetActiveAsync(id, true, _ct);
        Assert.True((await _host.SignIn.CheckPasswordSignInAsync(user, Password, lockoutOnFailure: false)).Succeeded);
    }

    [Fact]
    public async Task Staff_logins_are_not_affected_by_supplier_status()
    {
        var staff = new ApplicationUser { UserName = "clerk", Email = "clerk@shop.test", FullName = "Clerk" };
        var result = await _host.Users.CreateAsync(staff, Password);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));

        Assert.True(await AccountStatus.IsActiveAsync(_host.Db, staff, _ct));
    }

    [Fact]
    public async Task A_removed_supplier_counts_as_inactive()
    {
        var supplier = new Supplier { SupplierCode = "SUP-0900", SupplierName = "Gone" };
        _host.Db.Suppliers.Add(supplier);
        await _host.Db.SaveChangesAsync(_ct);
        var user = await PortalUserAsync(supplier.Id, "orphan");

        _host.Db.Suppliers.Remove(supplier); // soft delete, bypassing the login check on purpose
        await _host.Db.SaveChangesAsync(_ct);

        Assert.Equal(supplier.Id, user.SupplierId); // the login keeps its supplier link
        Assert.Equal(supplier.Id, await _host.Db.Users.AsNoTracking().Where(u => u.Id == user.Id).Select(u => u.SupplierId).SingleAsync(_ct));
        Assert.False(await AccountStatus.IsActiveAsync(_host.Db, user, _ct));
    }
}
