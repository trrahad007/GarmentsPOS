using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.People;

/// <summary>Employee records (PPL-03): codes, validation, the national ID, removal, and logins of former staff.</summary>
public sealed class EmployeeServiceTests : IAsyncLifetime
{
    private const string Password = "Employee-Pass1";
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _host.User.Permissions.UnionWith([Permissions.Administration.EmployeesView, Permissions.Administration.EmployeesManage]);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private EmployeeService Employees => _host.Scope.ServiceProvider.GetRequiredService<EmployeeService>();

    private static EmployeeInput Input(string name = "Nusrat Jahan", string? code = null) => new()
    {
        Code = code, FullName = name, Designation = "Sales associate", Phone = " 01712-345678 ", Email = "Nusrat@Shop.example",
        JoiningDate = new DateOnly(2025, 3, 1), NationalId = "1990 2690 1234",
    };

    private async Task<int> CreateAsync(string name = "Nusrat Jahan", string? code = null)
    {
        var result = await Employees.SaveAsync(null, Input(name, code), _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        return result.Value;
    }

    private async Task<ApplicationUser> LoginAsync(int employeeId, string userName)
    {
        var user = new ApplicationUser { UserName = userName, Email = userName + "@shop.test", FullName = userName, EmployeeId = employeeId, IsActive = true };
        var result = await _host.Users.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
        return user;
    }

    [Fact]
    public async Task New_employees_get_the_next_code_and_clean_values()
    {
        var first = await CreateAsync();
        await CreateAsync("Rafiq Ahmed");

        var employee = await _host.Db.Employees.AsNoTracking().SingleAsync(e => e.Id == first, _ct);
        Assert.Equal(("EMP-0001", "01712-345678", "nusrat@shop.example", "199026901234"), (employee.EmployeeCode, employee.Phone, employee.Email, employee.NationalId));
        Assert.Equal("EMP-0003", await Employees.NextCodeAsync(_ct));
    }

    [Fact]
    public async Task Codes_are_never_reused_and_stay_fixed()
    {
        var id = await CreateAsync(code: "emp-0040");
        Assert.True((await Employees.DeleteAsync(id, _ct)).IsSuccess);

        Assert.Equal("EMP-0041", await Employees.NextCodeAsync(_ct));
        Assert.Equal("employee.code_taken", (await Employees.SaveAsync(null, Input(code: "EMP-0040"), _ct)).Errors[0].Code);

        var other = await CreateAsync("Rafiq Ahmed");
        await Employees.SaveAsync(other, Input("Rafiq Ahmed", code: "EMP-9999"), _ct);
        Assert.Equal("EMP-0041", await _host.Db.Employees.Where(e => e.Id == other).Select(e => e.EmployeeCode).SingleAsync(_ct));
    }

    [Theory]
    [InlineData("", "Sales associate", null, null, "employee.name")]
    [InlineData("Nusrat", "", null, null, "employee.designation")]
    [InlineData("Nusrat", "Sales associate", "12", null, "employee.phone")]
    [InlineData("Nusrat", "Sales associate", null, "12345", "employee.nid")]
    [InlineData("Nusrat", "Sales associate", null, "12345ABCDE", "employee.nid")]
    public async Task Invalid_details_are_refused(string name, string designation, string? phone, string? nid, string error)
    {
        var result = await Employees.SaveAsync(null, Input() with { FullName = name, Designation = designation, Phone = phone, NationalId = nid }, _ct);

        Assert.Equal(error, result.Errors[0].Code);
        Assert.Empty(await _host.Db.Employees.ToListAsync(_ct));
    }

    [Fact]
    public async Task The_joining_date_is_required_and_not_in_the_future()
    {
        Assert.Equal("employee.joined", (await Employees.SaveAsync(null, Input() with { JoiningDate = null }, _ct)).Errors[0].Code);
        Assert.Equal("employee.joined", (await Employees.SaveAsync(null, Input() with { JoiningDate = new DateOnly(2026, 12, 12) }, _ct)).Errors[0].Code);
        Assert.True((await Employees.SaveAsync(null, Input() with { JoiningDate = new DateOnly(2026, 12, 11) }, _ct)).IsSuccess); // today in Dhaka
    }

    [Fact]
    public async Task Only_holders_of_employees_manage_see_the_full_national_id()
    {
        var id = await CreateAsync();
        Assert.Equal("199026901234", (await Employees.GetDetailsAsync(id, _ct))!.NationalId);

        _host.User.Permissions.Remove(Permissions.Administration.EmployeesManage);

        Assert.Equal("••••••••1234", (await Employees.GetDetailsAsync(id, _ct))!.NationalId);
    }

    [Fact]
    public async Task Employees_with_a_login_cannot_be_removed()
    {
        var id = await CreateAsync();
        await LoginAsync(id, "nusrat");

        var result = await Employees.DeleteAsync(id, _ct);

        Assert.Equal("employee.has_login", result.Errors[0].Code);
        var row = Assert.Single((await Employees.ListAsync(new EmployeeQuery(), _ct)).Items);
        Assert.Equal("nusrat", row.Login?.UserName);
        Assert.Equal("nusrat", (await Employees.GetDetailsAsync(id, _ct))!.Login?.UserName);
    }

    [Fact]
    public async Task The_list_filters_by_search_and_status()
    {
        await CreateAsync();
        var left = await CreateAsync("Rafiq Ahmed");
        await Employees.SaveAsync(left, Input("Rafiq Ahmed") with { Status = EmploymentStatus.Resigned }, _ct);

        Assert.Equal(2, (await Employees.ListAsync(new EmployeeQuery(), _ct)).TotalCount);
        Assert.Equal("Rafiq Ahmed", Assert.Single((await Employees.ListAsync(new EmployeeQuery(Status: EmploymentStatus.Resigned), _ct)).Items).FullName);
        Assert.Single((await Employees.ListAsync(new EmployeeQuery("Jahan"), _ct)).Items);
        Assert.Single((await Employees.ListAsync(new EmployeeQuery("EMP-0002"), _ct)).Items);
    }

    [Fact]
    public async Task Resigned_or_terminated_employees_cannot_sign_in_and_on_leave_can()
    {
        var id = await CreateAsync();
        var user = await LoginAsync(id, "nusrat");
        var principal = await _host.SignIn.CreateUserPrincipalAsync(user);
        Assert.True((await _host.SignIn.CheckPasswordSignInAsync(user, Password, lockoutOnFailure: false)).Succeeded);

        await Employees.SaveAsync(id, Input() with { Status = EmploymentStatus.OnLeave }, _ct);
        Assert.True(await AccountStatus.IsActiveAsync(_host.Db, user, _ct));

        await Employees.SaveAsync(id, Input() with { Status = EmploymentStatus.Resigned }, _ct);
        Assert.True((await _host.SignIn.CheckPasswordSignInAsync(user, Password, lockoutOnFailure: false)).IsNotAllowed);
        Assert.Null(await _host.SignIn.ValidateSecurityStampAsync(principal)); // existing sessions end at the next check

        await Employees.SaveAsync(id, Input() with { Status = EmploymentStatus.Terminated }, _ct);
        Assert.False(await AccountStatus.IsActiveAsync(_host.Db, user, _ct));

        await Employees.SaveAsync(id, Input() with { Status = EmploymentStatus.Active }, _ct);
        Assert.True((await _host.SignIn.CheckPasswordSignInAsync(user, Password, lockoutOnFailure: false)).Succeeded);
    }

    [Fact]
    public async Task A_removed_employee_counts_as_gone()
    {
        var employee = new Employee { EmployeeCode = "EMP-0900", FullName = "Gone", Designation = "Clerk", JoiningDate = new DateOnly(2024, 1, 1) };
        _host.Db.Employees.Add(employee);
        await _host.Db.SaveChangesAsync(_ct);
        var user = await LoginAsync(employee.Id, "orphan");

        _host.Db.Employees.Remove(employee); // soft delete, bypassing the login check on purpose
        await _host.Db.SaveChangesAsync(_ct);

        Assert.False(await AccountStatus.IsActiveAsync(_host.Db, user, _ct));
    }
}
