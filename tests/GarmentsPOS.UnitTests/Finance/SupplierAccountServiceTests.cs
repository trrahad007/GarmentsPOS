using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Finance;

/// <summary>Supplier payables (FIN-03): oldest-first payments, limits, registers, statement and vouchers.</summary>
public sealed class SupplierAccountServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _supplier;
    private int _other;
    private int _cash;
    private int _bank;
    private int _main;
    private (int Employee, string User) _manager;

    public async ValueTask InitializeAsync()
    {
        await _host.RoleSeeder.SeedAsync();
        await _host.ReferenceSeeder.SeedAsync(_ct);
        var supplier = new Supplier { SupplierCode = "SUP-0001", SupplierName = "Dhaka Fabrics" };
        var other = new Supplier { SupplierCode = "SUP-0002", SupplierName = "Chattogram Knitwear" };
        _host.Db.Suppliers.AddRange(supplier, other);
        await _host.Db.SaveChangesAsync(_ct);
        (_supplier, _other) = (supplier.Id, other.Id);
        _cash = await _host.Db.PaymentMethods.Where(m => m.Code == "CASH").Select(m => m.Id).SingleAsync(_ct);
        _bank = await _host.Db.PaymentMethods.Where(m => m.Code == "BANK").Select(m => m.Id).SingleAsync(_ct);
        _main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);

        var employee = new Employee { EmployeeCode = "EMP-mgr", FullName = "Nusrat Jahan", Designation = "Manager" };
        _host.Db.Employees.Add(employee);
        await _host.Db.SaveChangesAsync(_ct);
        var user = new ApplicationUser { UserName = "manager", Email = "manager@shop.test", FullName = "Nusrat Jahan", IsActive = true, EmployeeId = employee.Id };
        Assert.True((await _host.Users.CreateAsync(user, "Garments2026")).Succeeded);
        _manager = (employee.Id, user.Id);
        ActAs(Roles.Manager);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private SupplierAccountService Accounts => _host.Scope.ServiceProvider.GetRequiredService<SupplierAccountService>();

    private void ActAs(string role)
    {
        _host.User.UserId = _manager.User;
        _host.User.EmployeeId = _manager.Employee;
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(role));
    }

    /// <summary>A posted goods receipt owing <paramref name="accepted"/>; each one a few minutes after the last.</summary>
    private async Task<int> ReceiptAsync(decimal accepted, int? supplierId = null, string? invoice = null)
    {
        _host.Clock.UtcNow = _host.Clock.UtcNow.AddMinutes(5);
        var supplier = supplierId ?? _supplier;
        var order = new PurchaseOrder
        {
            PoNumber = "PO-T-" + Guid.NewGuid().ToString("N")[..8], SupplierId = supplier, WarehouseId = _main,
            OrderDate = new DateOnly(2026, 12, 11), Status = PurchaseOrderStatus.Received, ApprovedAt = _host.Clock.UtcNow,
        };
        _host.Db.PurchaseOrders.Add(order);
        await _host.Db.SaveChangesAsync(_ct);
        var receipt = new GoodsReceipt
        {
            GrnNumber = "GRN-T-" + Guid.NewGuid().ToString("N")[..8], PurchaseOrderId = order.Id, SupplierId = supplier, WarehouseId = _main,
            ReceivedAt = _host.Clock.UtcNow, ReceivedOn = new DateOnly(2026, 12, 11), AcceptedTotal = accepted, SupplierInvoiceNumber = invoice,
        };
        _host.Db.GoodsReceipts.Add(receipt);
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.ChangeTracker.Clear();
        return receipt.Id;
    }

    private async Task<SupplierPaid> PayAsync(SupplierPaymentRequest request, int? supplierId = null)
    {
        _host.Clock.UtcNow = _host.Clock.UtcNow.AddMinutes(5);
        var result = await Accounts.PayAsync(supplierId ?? _supplier, request, _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        _host.Db.ChangeTracker.Clear();
        return result.Value;
    }

    private async Task<string> RefusedAsync(SupplierPaymentRequest request, int? supplierId = null)
    {
        var result = await Accounts.PayAsync(supplierId ?? _supplier, request, _ct);
        Assert.True(result.IsFailure);
        _host.Db.ChangeTracker.Clear();
        return result.Errors[0].Code;
    }

    [Fact]
    public async Task A_payment_settles_the_oldest_receipts_first()
    {
        await ReceiptAsync(3000m, invoice: "DF-101");
        await ReceiptAsync(5000m);
        await ReceiptAsync(9000m, _other);

        var account = await Accounts.GetAccountAsync(_supplier, _ct);
        Assert.Equal((8000m, 2), (account!.TotalPayable, account.OpenReceipts.Count));

        var paid = await PayAsync(new SupplierPaymentRequest(_bank, 4000m, "CHQ-551"));

        Assert.Equal([3000m, 1000m], paid.Settled.Select(s => s.Amount));
        Assert.False(paid.ThroughRegister);
        var receipts = await _host.Db.GoodsReceipts.AsNoTracking().Where(g => g.SupplierId == _supplier).OrderBy(g => g.Id).Select(g => g.PaidAmount).ToListAsync(_ct);
        Assert.Equal([3000m, 1000m], receipts);
        Assert.Equal(4000m, (await Accounts.GetAccountAsync(_supplier, _ct))!.TotalPayable);
        Assert.Equal(new Dictionary<int, decimal> { [_supplier] = 4000m, [_other] = 9000m }, await Accounts.PayablesAsync([_supplier, _other], _ct));
        Assert.Empty(await _host.Scope.ServiceProvider.GetRequiredService<PaymentService>().FindReceiptMismatchesAsync(_ct));
    }

    [Fact]
    public async Task A_payment_can_target_one_receipt_and_never_exceeds_what_is_owed()
    {
        await ReceiptAsync(3000m);
        var newer = await ReceiptAsync(5000m);

        Assert.Equal(SupplierPaymentErrors.TooMuch, await RefusedAsync(new SupplierPaymentRequest(_bank, 5000.01m, "T1", GoodsReceiptId: newer)));
        Assert.Equal(SupplierPaymentErrors.TooMuch, await RefusedAsync(new SupplierPaymentRequest(_bank, 8000.01m, "T1")));
        Assert.Equal("payment.amount", await RefusedAsync(new SupplierPaymentRequest(_bank, 0m, "T1")));
        Assert.Equal("payment.reference", await RefusedAsync(new SupplierPaymentRequest(_bank, 100m)));

        var paid = await PayAsync(new SupplierPaymentRequest(_bank, 5000m, "T2", GoodsReceiptId: newer));

        Assert.Equal([5000m], paid.Settled.Select(s => s.Amount));
        Assert.Equal(SupplierPaymentErrors.NothingOwed, await RefusedAsync(new SupplierPaymentRequest(_bank, 1m, "T3", GoodsReceiptId: newer)));
        Assert.Equal(SupplierPaymentErrors.NothingOwed, await RefusedAsync(new SupplierPaymentRequest(_bank, 1m, "T3"), _other));
    }

    [Fact]
    public async Task Cash_comes_out_of_an_open_register_but_never_more_than_it_holds()
    {
        await ReceiptAsync(3000m);
        var register = await _host.Db.CashRegisters.OrderBy(r => r.Name).Select(r => r.Id).FirstAsync(_ct);
        var registers = _host.Scope.ServiceProvider.GetRequiredService<CashRegisterService>();
        Assert.True((await registers.OpenAsync(register, 1000m, null, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        Assert.Equal(SupplierPaymentErrors.NotEnoughCash, await RefusedAsync(new SupplierPaymentRequest(_cash, 1500m)));
        var paid = await PayAsync(new SupplierPaymentRequest(_cash, 800m));

        Assert.True(paid.ThroughRegister);
        Assert.Equal(200m, (await registers.MyOpenSessionAsync(_ct))!.Cash.ExpectedCash);
    }

    [Fact]
    public async Task Without_a_register_cash_is_recorded_as_paid_from_the_office()
    {
        await ReceiptAsync(3000m);

        var paid = await PayAsync(new SupplierPaymentRequest(_cash, 3000m));

        Assert.False(paid.ThroughRegister);
        Assert.Null(await _host.Db.Payments.Where(p => p.Id == paid.PaymentId).Select(p => p.CashRegisterSessionId).SingleAsync(_ct));
    }

    [Fact]
    public async Task Only_managers_pay_and_only_balance_holders_see_what_is_owed()
    {
        await ReceiptAsync(3000m);

        ActAs(Roles.InventoryOfficer);
        Assert.Equal(SupplierPaymentErrors.Forbidden, await RefusedAsync(new SupplierPaymentRequest(_bank, 100m, "T1")));
        Assert.Null(await Accounts.GetAccountAsync(_supplier, _ct));
        Assert.Null(await Accounts.StatementAsync(_supplier, null, null, _ct));
        Assert.Empty(await Accounts.PayablesAsync([_supplier], _ct));

        ActAs(Roles.Admin); // sees balances, can't pay
        Assert.NotNull(await Accounts.GetAccountAsync(_supplier, _ct));
        Assert.Equal(SupplierPaymentErrors.Forbidden, await RefusedAsync(new SupplierPaymentRequest(_bank, 100m, "T1")));
        ActAs(Roles.Manager);
        Assert.Equal(SupplierPaymentErrors.NotFound, await RefusedAsync(new SupplierPaymentRequest(_bank, 100m, "T1"), 999));
    }

    [Fact]
    public async Task The_statement_runs_to_what_is_owed_and_voided_payments_drop_out()
    {
        await ReceiptAsync(3000m, invoice: "DF-101");
        await PayAsync(new SupplierPaymentRequest(_bank, 1000m, "T1"));
        await ReceiptAsync(2000m);
        var voided = await PayAsync(new SupplierPaymentRequest(_bank, 500m, "T2"));
        var payment = await _host.Db.Payments.AsNoTracking().SingleAsync(p => p.Id == voided.PaymentId, _ct);
        Assert.True((await _host.Scope.ServiceProvider.GetRequiredService<PaymentService>().VoidAsync(payment.Id, payment.Version, "Bounced", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var statement = await Accounts.StatementAsync(_supplier, null, null, _ct);

        Assert.Equal([SupplierStatementEntryKind.GoodsReceived, SupplierStatementEntryKind.Payment, SupplierStatementEntryKind.GoodsReceived],
            statement!.Entries.Select(e => e.Kind));
        Assert.Contains("their invoice DF-101", statement.Entries[0].Description, StringComparison.Ordinal);
        Assert.Equal((5000m, 1000m, 4000m), (statement.TotalOwed, statement.TotalPaid, statement.ClosingBalance));
        Assert.Equal(4000m, (await Accounts.GetAccountAsync(_supplier, _ct))!.TotalPayable);
        var later = await Accounts.StatementAsync(_supplier, statement.To.AddDays(1), null, _ct);
        Assert.Equal((4000m, 0), (later!.OpeningBalance, later.Entries.Count));
    }

    [Fact]
    public async Task A_voucher_belongs_to_its_own_supplier()
    {
        await ReceiptAsync(3000m, invoice: "DF-101");
        var paid = await PayAsync(new SupplierPaymentRequest(_bank, 1200m, "CHQ-1"));

        var voucher = await Accounts.VoucherAsync(_supplier, paid.PaymentId, _ct);

        Assert.Equal((1200m, 1800m, "Nusrat Jahan"), (voucher!.Amount, voucher.PayableNow, voucher.PaidBy));
        Assert.Equal("DF-101", voucher.Settled.Single().SupplierInvoiceNumber);
        Assert.Null(await Accounts.VoucherAsync(_other, paid.PaymentId, _ct));
    }

    [Fact]
    public async Task The_supplier_list_can_show_only_suppliers_the_shop_owes()
    {
        await ReceiptAsync(9000m, _other);
        var paidOff = await ReceiptAsync(1000m);
        await PayAsync(new SupplierPaymentRequest(_bank, 1000m, "T1", GoodsReceiptId: paidOff));

        var owed = await _host.Scope.ServiceProvider.GetRequiredService<SupplierService>().ListAsync(new SupplierQuery(Owed: true), _ct);

        Assert.Equal([_other], owed.Items.Select(s => s.Id));
    }
}
