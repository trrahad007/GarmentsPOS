using GarmentsPOS.Application.Common.Validation;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Finance;

/// <summary>Customer dues (FIN-02): oldest-first collection, limits, registers, statement and receipts.</summary>
public sealed class CustomerAccountServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _tshirt;   // ৳500
    private int _polo;     // ৳800
    private int _cash;
    private int _bkash;
    private int _ayesha;   // credit limit ৳5,000
    private int _karim;    // credit limit ৳5,000
    private (int Employee, string User) _cashier;
    private (int Employee, string User) _manager;
    private int _session;

    public async ValueTask InitializeAsync()
    {
        await _host.RoleSeeder.SeedAsync();
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit, Permissions.Inventory.OpeningBalance]);
        var category = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        var m = await _host.Db.Sizes.Where(s => s.Name == "M").Select(s => s.Id).ToListAsync(_ct);
        var navy = await _host.Db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).ToListAsync(_ct);
        var tee = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Tee", StyleCode = "TEE-1", CategoryId = category, DefaultSellingPrice = 500m }, _ct)).Value;
        var polo = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Polo", StyleCode = "POL-1", CategoryId = category, DefaultSellingPrice = 800m }, _ct)).Value;
        await _host.Products.GenerateVariantsAsync(tee, new GenerateVariantsInput { SizeIds = m, ColorIds = navy }, _ct);
        await _host.Products.GenerateVariantsAsync(polo, new GenerateVariantsInput { SizeIds = m, ColorIds = navy }, _ct);
        _tshirt = await _host.Db.ProductVariants.Where(v => v.ProductId == tee).Select(v => v.Id).SingleAsync(_ct);
        _polo = await _host.Db.ProductVariants.Where(v => v.ProductId == polo).Select(v => v.Id).SingleAsync(_ct);
        var main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        Assert.True((await _host.Scope.ServiceProvider.GetRequiredService<OpeningStockService>()
            .PostAsync(new OpeningStockInput(main, [new(_tshirt, 20, 300m), new(_polo, 20, 450m)]), _ct)).IsSuccess);
        _cash = await _host.Db.PaymentMethods.Where(x => x.Code == "CASH").Select(x => x.Id).SingleAsync(_ct);
        _bkash = await _host.Db.PaymentMethods.Where(x => x.Code == "BKASH").Select(x => x.Id).SingleAsync(_ct);
        _ayesha = await CustomerAsync("Ayesha Siddiqua", "01712345678");
        _karim = await CustomerAsync("Karim Ahmed", "01811202026");

        _cashier = await StaffAsync("cashier", "Farzana Akter", Roles.SalesEmployee);
        _manager = await StaffAsync("manager", "Nusrat Jahan", Roles.Manager);
        var register = await _host.Db.CashRegisters.OrderBy(r => r.Name).Select(r => r.Id).FirstAsync(_ct);
        ActAs(_cashier, Roles.SalesEmployee);
        _session = (await _host.Scope.ServiceProvider.GetRequiredService<CashRegisterService>().OpenAsync(register, 1000m, null, _ct)).Value;
        _host.Db.ChangeTracker.Clear();
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private CustomerAccountService Accounts => _host.Scope.ServiceProvider.GetRequiredService<CustomerAccountService>();

    private async Task<int> CustomerAsync(string name, string phone)
    {
        var customer = new Customer { CustomerCode = "CUS-" + phone[^4..], FullName = name, Phone = phone, PhoneKey = ContactFormat.PhoneKey(phone), CreditLimit = 5000m };
        _host.Db.Customers.Add(customer);
        await _host.Db.SaveChangesAsync(_ct);
        return customer.Id;
    }

    private async Task<(int, string)> StaffAsync(string userName, string name, string role)
    {
        var employee = new Employee { EmployeeCode = "EMP-" + userName, FullName = name, Designation = role };
        _host.Db.Employees.Add(employee);
        await _host.Db.SaveChangesAsync(_ct);
        var user = new ApplicationUser { UserName = userName, Email = userName + "@shop.test", FullName = name, IsActive = true, EmployeeId = employee.Id };
        Assert.True((await _host.Users.CreateAsync(user, "Garments2026")).Succeeded);
        Assert.True((await _host.Users.AddToRoleAsync(user, role)).Succeeded);
        return (employee.Id, user.Id);
    }

    private void ActAs((int Employee, string User) staff, string role)
    {
        _host.User.UserId = staff.User;
        _host.User.EmployeeId = staff.Employee;
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(role));
    }

    /// <summary>A sale on credit (or part-paid in cash) for a customer, made by the cashier.</summary>
    private async Task<int> SellAsync(int customer, int variant, int quantity, decimal cashDown = 0m)
    {
        ActAs(_cashier, Roles.SalesEmployee);
        var result = await _host.Scope.ServiceProvider.GetRequiredService<CheckoutService>().CheckoutAsync(new CheckoutRequest(
            Guid.NewGuid(), [new(variant, quantity)], cashDown > 0 ? [new Tender(_cash, cashDown)] : [], CustomerId: customer), _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        _host.Db.ChangeTracker.Clear();
        return result.Value.SaleId;
    }

    private async Task<DueCollected> CollectAsync(int customer, DueCollectionRequest request)
    {
        var result = await Accounts.CollectAsync(customer, request, _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        _host.Db.ChangeTracker.Clear();
        return result.Value;
    }

    private async Task<string> RefusedAsync(int customer, DueCollectionRequest request)
    {
        var result = await Accounts.CollectAsync(customer, request, _ct);
        Assert.True(result.IsFailure);
        _host.Db.ChangeTracker.Clear();
        return result.Errors[0].Code;
    }

    [Fact]
    public async Task A_collection_settles_the_oldest_invoices_first_and_cash_goes_into_the_register()
    {
        var first = await SellAsync(_ayesha, _tshirt, 2);              // ৳1,000 due
        var second = await SellAsync(_ayesha, _polo, 1, cashDown: 300m); // ৳500 due

        var account = await Accounts.GetAccountAsync(_ayesha, _ct);
        Assert.Equal((1500m, 3500m), (account!.TotalDue, account.AvailableCredit));
        Assert.Equal([first, second], account.OpenInvoices.Select(i => i.SaleId));

        var collected = await CollectAsync(_ayesha, new DueCollectionRequest(_cash, 1200m));

        Assert.Equal([1000m, 200m], collected.Settled.Select(s => s.Amount));
        var sales = await _host.Db.Sales.AsNoTracking().OrderBy(s => s.Id).Select(s => new { s.PaidAmount, s.DueAmount }).ToListAsync(_ct);
        Assert.Equal([(1000m, 0m), (500m, 300m)], sales.Select(s => (s.PaidAmount, s.DueAmount)));
        var payment = await _host.Db.Payments.AsNoTracking().SingleAsync(p => p.PaymentNumber == collected.PaymentNumber, _ct);
        Assert.Equal((_ayesha, (int?)_session, PaymentDirection.Inbound), (payment.CustomerId!.Value, payment.CashRegisterSessionId, payment.Direction));
        var register = await _host.Scope.ServiceProvider.GetRequiredService<CashRegisterService>().MyOpenSessionAsync(_ct);
        Assert.Equal(1000m + 300m + 1200m, register!.Cash.ExpectedCash);
        Assert.Equal(300m, (await Accounts.GetAccountAsync(_ayesha, _ct))!.TotalDue);
        Assert.Empty(await _host.Scope.ServiceProvider.GetRequiredService<PaymentService>().FindReceiptMismatchesAsync(_ct));
    }

    [Fact]
    public async Task A_collection_can_target_one_invoice_and_never_exceeds_what_is_due()
    {
        await SellAsync(_ayesha, _tshirt, 1); // ৳500, older
        var newer = await SellAsync(_ayesha, _polo, 1); // ৳800

        Assert.Equal(DueCollectionErrors.TooMuch, await RefusedAsync(_ayesha, new DueCollectionRequest(_cash, 900m, SaleId: newer)));
        Assert.Equal(DueCollectionErrors.TooMuch, await RefusedAsync(_ayesha, new DueCollectionRequest(_cash, 1300.01m)));
        Assert.Equal("payment.amount", await RefusedAsync(_ayesha, new DueCollectionRequest(_cash, 10.005m)));

        var collected = await CollectAsync(_ayesha, new DueCollectionRequest(_cash, 800m, SaleId: newer));

        Assert.Equal([800m], collected.Settled.Select(s => s.Amount));
        Assert.Equal(0m, await _host.Db.Sales.Where(s => s.Id == newer).Select(s => s.DueAmount).SingleAsync(_ct));
        Assert.Equal(DueCollectionErrors.NothingDue, await RefusedAsync(_ayesha, new DueCollectionRequest(_cash, 1m, SaleId: newer)));
        Assert.Equal(DueCollectionErrors.NothingDue, await RefusedAsync(_karim, new DueCollectionRequest(_cash, 1m)));
    }

    [Fact]
    public async Task Cash_needs_the_collectors_open_register_but_mobile_money_does_not()
    {
        await SellAsync(_ayesha, _polo, 1);
        ActAs(_manager, Roles.Manager); // no register open

        Assert.Equal(DueCollectionErrors.NoRegister, await RefusedAsync(_ayesha, new DueCollectionRequest(_cash, 100m)));
        Assert.Equal("payment.reference", await RefusedAsync(_ayesha, new DueCollectionRequest(_bkash, 100m)));
        var collected = await CollectAsync(_ayesha, new DueCollectionRequest(_bkash, 100m, "TRX900"));

        var payment = await _host.Db.Payments.AsNoTracking().SingleAsync(p => p.Id == collected.PaymentId, _ct);
        Assert.Equal(((int?)null, "TRX900"), (payment.CashRegisterSessionId, payment.TransactionReference));
    }

    [Fact]
    public async Task Only_staff_who_collect_dues_can_and_unknown_customers_are_not_found()
    {
        await SellAsync(_ayesha, _polo, 1);
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(Roles.InventoryOfficer));

        Assert.Equal(DueCollectionErrors.Forbidden, await RefusedAsync(_ayesha, new DueCollectionRequest(_bkash, 100m, "TRX1")));
        ActAs(_cashier, Roles.SalesEmployee);
        Assert.Equal(DueCollectionErrors.NotFound, await RefusedAsync(999, new DueCollectionRequest(_bkash, 100m, "TRX1")));
        Assert.Null(await Accounts.GetAccountAsync(999, _ct));
    }

    [Fact]
    public async Task The_statement_runs_to_what_the_customer_owes_and_includes_cancellations()
    {
        void Later() => _host.Clock.UtcNow = _host.Clock.UtcNow.AddMinutes(5);
        await SellAsync(_ayesha, _tshirt, 2, cashDown: 400m);             // ৳1,000 sale, ৳400 paid → ৳600 due
        Later();
        var cancelled = await SellAsync(_ayesha, _polo, 1, cashDown: 800m); // paid in full, then cancelled and refunded
        Later();
        ActAs(_cashier, Roles.SalesEmployee);
        await CollectAsync(_ayesha, new DueCollectionRequest(_cash, 250m));
        Later();
        ActAs(_manager, Roles.Manager);
        var version = await _host.Db.Sales.Where(s => s.Id == cancelled).Select(s => s.Version).SingleAsync(_ct);
        Assert.True((await _host.Scope.ServiceProvider.GetRequiredService<SaleCancellationService>().CancelAsync(cancelled, version, "Wrong size", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var statement = await Accounts.StatementAsync(_ayesha, null, null, _ct);

        Assert.NotNull(statement);
        Assert.Equal(
            [StatementEntryKind.Sale, StatementEntryKind.Payment, StatementEntryKind.Sale, StatementEntryKind.Payment, StatementEntryKind.Payment,
             StatementEntryKind.Cancellation, StatementEntryKind.Refund],
            statement.Entries.Select(e => e.Kind));
        Assert.Equal((1800m + 800m, 400m + 800m + 250m + 800m), (statement.TotalDebit, statement.TotalCredit));
        Assert.Equal(350m, statement.ClosingBalance);
        Assert.Equal(350m, statement.Entries[^1].Balance);
        Assert.Equal(350m, (await Accounts.GetAccountAsync(_ayesha, _ct))!.TotalDue);

        var today = statement.To;
        var later = await Accounts.StatementAsync(_ayesha, today.AddDays(1), today.AddDays(2), _ct);
        Assert.Equal((350m, 0, 350m), (later!.OpeningBalance, later.Entries.Count, later.ClosingBalance));
    }

    [Fact]
    public async Task A_money_receipt_belongs_to_its_own_customer()
    {
        await SellAsync(_ayesha, _polo, 1);
        var collected = await CollectAsync(_ayesha, new DueCollectionRequest(_cash, 300m));

        var receipt = await Accounts.ReceiptAsync(_ayesha, collected.PaymentId, _ct);
        Assert.NotNull(receipt);
        Assert.Equal((300m, 500m, "Farzana Akter"), (receipt.Amount, receipt.DueNow, receipt.ReceivedBy));
        Assert.Null(await Accounts.ReceiptAsync(_karim, collected.PaymentId, _ct));
    }

    [Fact]
    public async Task The_customer_list_can_show_only_customers_who_owe_money()
    {
        await SellAsync(_karim, _polo, 1);

        var owing = await _host.Scope.ServiceProvider.GetRequiredService<CustomerService>().ListAsync(new CustomerQuery(WithDue: true), _ct);

        Assert.Equal([_karim], owing.Items.Select(c => c.Id));
        Assert.Equal(800m, (await Accounts.DuesAsync([_ayesha, _karim], _ct)).Single(d => d.Key == _karim).Value);
    }
}
