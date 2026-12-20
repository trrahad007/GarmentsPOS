using GarmentsPOS.Application.Features.Administration;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Administration;

/// <summary>Payment methods and cash registers (SYS-03b).</summary>
public sealed class TillSetupServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.Add(Permissions.Administration.SettingsBusiness);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private TillSetupService Till => _host.Scope.ServiceProvider.GetRequiredService<TillSetupService>();

    private Task<int> WarehouseAsync(string code) => _host.Db.Warehouses.Where(w => w.Code == code).Select(w => w.Id).SingleAsync(_ct);

    [Fact]
    public async Task The_list_shows_the_seeded_methods_but_not_exchange_credit()
    {
        var methods = await Till.PaymentMethodsAsync(_ct);

        Assert.Equal(["CASH", "CARD", "BKASH", "NAGAD", "BANK"], methods.Select(m => m.Code));
        Assert.DoesNotContain(methods, m => m.Code == "EXCHANGE");
        var exchange = await _host.Db.PaymentMethods.Where(m => m.IsInternal).Select(m => m.Id).SingleAsync(_ct);
        Assert.Equal("till.method_not_found", (await Till.SavePaymentMethodAsync(exchange, new PaymentMethodInput { Name = "Credit" }, _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task New_methods_are_never_cash_and_codes_stay_fixed()
    {
        var id = (await Till.SavePaymentMethodAsync(null, new PaymentMethodInput { Code = "rocket", Name = "Rocket", RequiresReference = true, SortOrder = 45 }, _ct)).Value;

        var method = await _host.Db.PaymentMethods.AsNoTracking().SingleAsync(m => m.Id == id, _ct);
        Assert.Equal(("ROCKET", false, true), (method.Code, method.IsCash, method.RequiresReference));
        Assert.Equal("till.method_code_taken", (await Till.SavePaymentMethodAsync(null, new PaymentMethodInput { Code = "ROCKET", Name = "Rocket 2" }, _ct)).Errors[0].Code);
        Assert.Equal("till.method_name_taken", (await Till.SavePaymentMethodAsync(null, new PaymentMethodInput { Code = "RKT", Name = "rocket" }, _ct)).Errors[0].Code);

        Assert.True((await Till.SavePaymentMethodAsync(id, new PaymentMethodInput { Code = "OTHER", Name = "Rocket", IsActive = false }, _ct)).IsSuccess);
        method = await _host.Db.PaymentMethods.AsNoTracking().SingleAsync(m => m.Id == id, _ct);
        Assert.Equal(("ROCKET", false), (method.Code, method.IsActive));
    }

    [Fact]
    public async Task The_cash_method_cannot_be_switched_off()
    {
        var cash = await _host.Db.PaymentMethods.Where(m => m.Code == "CASH").Select(m => m.Id).SingleAsync(_ct);

        var result = await Till.SavePaymentMethodAsync(cash, new PaymentMethodInput { Name = "Cash", IsActive = false, SortOrder = 10 }, _ct);

        Assert.Equal("till.cash_needed", result.Errors[0].Code);
        Assert.True(await _host.Db.PaymentMethods.Where(m => m.Id == cash).Select(m => m.IsActive).SingleAsync(_ct));
    }

    [Fact]
    public async Task Registers_sell_from_an_active_sellable_warehouse_with_a_unique_name()
    {
        var main = await WarehouseAsync("MAIN");
        var back = await WarehouseAsync("BACK");

        Assert.Equal("till.register_warehouse", (await Till.SaveRegisterAsync(null, new RegisterInput { Name = "Counter 3", WarehouseId = back }, _ct)).Errors[0].Code);
        Assert.Equal("till.register_name_taken", (await Till.SaveRegisterAsync(null, new RegisterInput { Name = "counter 1", WarehouseId = main }, _ct)).Errors[0].Code);
        var id = (await Till.SaveRegisterAsync(null, new RegisterInput { Name = "Counter 3", WarehouseId = main }, _ct)).Value;

        Assert.Contains(await Till.RegistersAsync(_ct), r => r.Id == id && r.Warehouse == "Main Store" && r.IsActive);
        Assert.Equal([main], (await Till.SellableWarehousesAsync(_ct)).Select(w => w.Id));
    }

    [Fact]
    public async Task An_open_register_stays_on_and_in_its_warehouse()
    {
        var main = await WarehouseAsync("MAIN");
        var register = await _host.Db.CashRegisters.Where(r => r.Name == "Counter 1").Select(r => r.Id).SingleAsync(_ct);
        var employee = new Employee { EmployeeCode = "EMP-0001", FullName = "Cashier", Designation = "Cashier", JoiningDate = new DateOnly(2025, 1, 1) };
        _host.Db.Employees.Add(employee);
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.CashRegisterSessions.Add(new CashRegisterSession
        {
            CashRegisterId = register, OpenedByEmployeeId = employee.Id, OpenedAt = _host.Clock.UtcNow, BusinessDate = new DateOnly(2026, 12, 11), OpeningFloat = 500m,
        });
        await _host.Db.SaveChangesAsync(_ct);

        Assert.Equal("till.register_open", (await Till.SaveRegisterAsync(register, new RegisterInput { Name = "Counter 1", WarehouseId = main, IsActive = false }, _ct)).Errors[0].Code);
        Assert.True((await Till.SaveRegisterAsync(register, new RegisterInput { Name = "Front counter", WarehouseId = main }, _ct)).IsSuccess); // renaming is fine
        Assert.True(Assert.Single(await Till.RegistersAsync(_ct), r => r.Id == register).HasOpenSession);
    }

    [Fact]
    public async Task Without_settings_business_nothing_is_shown_or_changed()
    {
        _host.User.Permissions.Clear();

        Assert.Empty(await Till.PaymentMethodsAsync(_ct));
        Assert.Empty(await Till.RegistersAsync(_ct));
        Assert.Equal("till.not_allowed", (await Till.SavePaymentMethodAsync(null, new PaymentMethodInput { Code = "X1", Name = "X" }, _ct)).Errors[0].Code);
        Assert.Equal("till.not_allowed", (await Till.SaveRegisterAsync(null, new RegisterInput { Name = "X", WarehouseId = 1 }, _ct)).Errors[0].Code);
    }
}
