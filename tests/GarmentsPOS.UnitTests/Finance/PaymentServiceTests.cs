using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Finance;

/// <summary>Payments and allocations (FIN-01): partial settlement, limits, references, voiding and transactions.</summary>
public sealed class PaymentServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _supplier;
    private int _otherSupplier;
    private int _cash;
    private int _bkash;
    private int _main;

    public async ValueTask InitializeAsync()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);
        var supplier = new Supplier { SupplierCode = "SUP-0001", SupplierName = "Dhaka Fabrics" };
        var other = new Supplier { SupplierCode = "SUP-0002", SupplierName = "Chattogram Knitwear" };
        _host.Db.Suppliers.AddRange(supplier, other);
        await _host.Db.SaveChangesAsync(_ct);
        (_supplier, _otherSupplier) = (supplier.Id, other.Id);
        _cash = await _host.Db.PaymentMethods.Where(m => m.Code == "CASH").Select(m => m.Id).SingleAsync(_ct);
        _bkash = await _host.Db.PaymentMethods.Where(m => m.Code == "BKASH").Select(m => m.Id).SingleAsync(_ct);
        _main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private PaymentService Payments => _host.Scope.ServiceProvider.GetRequiredService<PaymentService>();

    /// <summary>A posted goods receipt owing <paramref name="accepted"/> to the supplier.</summary>
    private async Task<int> ReceiptAsync(decimal accepted, int? supplierId = null)
    {
        var supplier = supplierId ?? _supplier;
        var order = new PurchaseOrder
        {
            PoNumber = "PO-T-" + Guid.NewGuid().ToString("N")[..8], SupplierId = supplier, WarehouseId = _main,
            OrderDate = new DateOnly(2026, 12, 16), Status = PurchaseOrderStatus.Received, ApprovedAt = _host.Clock.UtcNow,
        };
        _host.Db.PurchaseOrders.Add(order);
        await _host.Db.SaveChangesAsync(_ct);
        var receipt = new GoodsReceipt
        {
            GrnNumber = "GRN-T-" + Guid.NewGuid().ToString("N")[..8], PurchaseOrderId = order.Id, SupplierId = supplier, WarehouseId = _main,
            ReceivedAt = _host.Clock.UtcNow, ReceivedOn = new DateOnly(2026, 12, 16), AcceptedTotal = accepted,
        };
        _host.Db.GoodsReceipts.Add(receipt);
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.ChangeTracker.Clear();
        return receipt.Id;
    }

    private static PaymentRequest ToSupplier(int supplierId, decimal amount, params (int Receipt, decimal Amount)[] allocations) =>
        new(PaymentDirection.Outbound, 0, amount, allocations.Select(a => new AllocationRequest(AllocationTarget.GoodsReceipt, a.Receipt, a.Amount)).ToList(),
            SupplierId: supplierId);

    private async Task<string> RefusedAsync(PaymentRequest request)
    {
        var result = await Payments.PostAsync(request, _ct);
        Assert.True(result.IsFailure);
        _host.Db.ChangeTracker.Clear();
        return result.Errors[0].Code;
    }

    private async Task<PostedPayment> PostAsync(PaymentRequest request)
    {
        var result = await Payments.PostAsync(request, _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        _host.Db.ChangeTracker.Clear();
        return result.Value;
    }

    [Fact]
    public async Task A_part_payment_leaves_the_rest_outstanding()
    {
        var receipt = await ReceiptAsync(10_000m);

        var posted = await PostAsync(ToSupplier(_supplier, 4000m, (receipt, 4000m)) with { PaymentMethodId = _cash });

        Assert.Matches(@"^PAY-\d{4}-000001$", posted.PaymentNumber);
        Assert.Equal(6000m, await Payments.ReceiptOutstandingAsync(receipt, _ct));
        Assert.Equal(6000m, await Payments.SupplierPayableAsync(_supplier, _ct));
        var details = (await Payments.GetAsync(posted.Id, _ct))!;
        Assert.Equal((PaymentDirection.Outbound, 4000m, "Cash", "Dhaka Fabrics", PaymentStatus.Posted), (details.Direction, details.Amount, details.MethodName, details.PartyName, details.Status));
        var allocation = Assert.Single(details.Allocations);
        Assert.Equal((receipt, 4000m), (allocation.TargetId, allocation.Amount));
    }

    [Fact]
    public async Task One_payment_can_settle_several_receipts_and_one_receipt_several_payments()
    {
        var first = await ReceiptAsync(3000m);
        var second = await ReceiptAsync(5000m);

        await PostAsync(ToSupplier(_supplier, 4000m, (first, 3000m), (second, 1000m)) with { PaymentMethodId = _cash });
        await PostAsync(ToSupplier(_supplier, 2500m, (second, 2500m)) with { PaymentMethodId = _cash });

        Assert.Equal(0m, await Payments.ReceiptOutstandingAsync(first, _ct));
        Assert.Equal(1500m, await Payments.ReceiptOutstandingAsync(second, _ct));
        Assert.Equal(1500m, await Payments.SupplierPayableAsync(_supplier, _ct));
        Assert.Empty(await Payments.FindReceiptMismatchesAsync(_ct));
    }

    [Fact]
    public async Task A_receipt_cannot_be_paid_more_than_is_owed()
    {
        var receipt = await ReceiptAsync(1000m);
        await PostAsync(ToSupplier(_supplier, 700m, (receipt, 700m)) with { PaymentMethodId = _cash });

        Assert.Equal("payment.over_settled", await RefusedAsync(ToSupplier(_supplier, 300.01m, (receipt, 300.01m)) with { PaymentMethodId = _cash }));
        await PostAsync(ToSupplier(_supplier, 300m, (receipt, 300m)) with { PaymentMethodId = _cash });
        Assert.Equal("payment.over_settled", await RefusedAsync(ToSupplier(_supplier, 1m, (receipt, 1m)) with { PaymentMethodId = _cash }));
    }

    [Fact]
    public async Task Allocations_must_add_up_and_be_sensible()
    {
        var receipt = await ReceiptAsync(1000m);
        var other = await ReceiptAsync(1000m);

        Assert.Equal("payment.allocations", await RefusedAsync(ToSupplier(_supplier, 500m, (receipt, 400m)) with { PaymentMethodId = _cash }));
        Assert.Equal("payment.allocations", await RefusedAsync(ToSupplier(_supplier, 500m) with { PaymentMethodId = _cash }));
        Assert.Equal("payment.allocations", await RefusedAsync(ToSupplier(_supplier, 500m, (receipt, 250m), (receipt, 250m)) with { PaymentMethodId = _cash }));
        Assert.Equal("payment.allocations", await RefusedAsync(ToSupplier(_supplier, 500m, (receipt, 500.5m), (other, -0.5m)) with { PaymentMethodId = _cash }));
        Assert.Equal("payment.allocations", await RefusedAsync(ToSupplier(_supplier, 100m, (999_999, 100m)) with { PaymentMethodId = _cash }));
        Assert.Equal("payment.amount", await RefusedAsync(ToSupplier(_supplier, 0m) with { PaymentMethodId = _cash }));
        Assert.Equal("payment.amount", await RefusedAsync(ToSupplier(_supplier, 10.001m, (receipt, 10.001m)) with { PaymentMethodId = _cash }));
        Assert.Empty(await _host.Db.Payments.ToListAsync(_ct));
    }

    [Fact]
    public async Task A_receipt_is_settled_only_by_a_payment_to_its_own_supplier()
    {
        var receipt = await ReceiptAsync(1000m);

        Assert.Equal("payment.allocations", await RefusedAsync(ToSupplier(_otherSupplier, 100m, (receipt, 100m)) with { PaymentMethodId = _cash }));
        Assert.Equal("payment.allocations", await RefusedAsync(ToSupplier(_supplier, 100m, (receipt, 100m)) with { PaymentMethodId = _cash, Direction = PaymentDirection.Inbound }));
        Assert.Equal("payment.party", await RefusedAsync(ToSupplier(_supplier, 100m, (receipt, 100m)) with { PaymentMethodId = _cash, CustomerId = 1 }));
    }

    [Fact]
    public async Task Mobile_banking_needs_a_transaction_id_that_is_used_only_once()
    {
        var receipt = await ReceiptAsync(5000m);
        var bkash = ToSupplier(_supplier, 1000m, (receipt, 1000m)) with { PaymentMethodId = _bkash };

        Assert.Equal("payment.reference", await RefusedAsync(bkash));
        await PostAsync(bkash with { TransactionReference = " 9AB7CD12EF " });
        var again = await Payments.PostAsync(bkash with { TransactionReference = "9AB7CD12EF" }, _ct);

        Assert.Equal("payment.reference_used", again.Errors[0].Code);
        Assert.Contains("PAY-", again.Errors[0].Message, StringComparison.Ordinal);
        Assert.Equal("9AB7CD12EF", await _host.Db.Payments.Select(p => p.TransactionReference).SingleAsync(_ct));
    }

    [Fact]
    public async Task Inactive_methods_cannot_be_used()
    {
        var receipt = await ReceiptAsync(1000m);
        await _host.Db.PaymentMethods.Where(m => m.Id == _cash).ExecuteUpdateAsync(s => s.SetProperty(m => m.IsActive, false), _ct);

        Assert.Equal("payment.method", await RefusedAsync(ToSupplier(_supplier, 100m, (receipt, 100m)) with { PaymentMethodId = _cash }));
    }

    [Fact]
    public async Task Money_goes_only_through_my_own_open_register()
    {
        var receipt = await ReceiptAsync(1000m);
        var me = new Employee { EmployeeCode = "EMP-1", FullName = "Farzana Akter", Designation = "Sales" };
        var colleague = new Employee { EmployeeCode = "EMP-2", FullName = "Sabbir Hasan", Designation = "Sales" };
        _host.Db.Employees.AddRange(me, colleague);
        await _host.Db.SaveChangesAsync(_ct);
        var registers = await _host.Db.CashRegisters.OrderBy(r => r.Name).Select(r => r.Id).ToListAsync(_ct);
        var mine = new CashRegisterSession { CashRegisterId = registers[0], OpenedByEmployeeId = me.Id, OpenedAt = _host.Clock.UtcNow };
        var theirs = new CashRegisterSession { CashRegisterId = registers[1], OpenedByEmployeeId = colleague.Id, OpenedAt = _host.Clock.UtcNow };
        _host.Db.CashRegisterSessions.AddRange(mine, theirs);
        await _host.Db.SaveChangesAsync(_ct);
        _host.User.EmployeeId = me.Id;
        var request = ToSupplier(_supplier, 100m, (receipt, 100m)) with { PaymentMethodId = _cash };

        Assert.Equal("payment.session", await RefusedAsync(request with { CashRegisterSessionId = theirs.Id }));
        var posted = await PostAsync(request with { CashRegisterSessionId = mine.Id });

        Assert.Equal(mine.Id, (await Payments.GetAsync(posted.Id, _ct))!.CashRegisterSessionId);
    }

    [Fact]
    public async Task Voiding_needs_permission_and_a_reason_and_reopens_the_balance()
    {
        var receipt = await ReceiptAsync(1000m);
        var posted = await PostAsync(ToSupplier(_supplier, 600m, (receipt, 600m)) with { PaymentMethodId = _cash });
        var version = (await Payments.GetAsync(posted.Id, _ct))!.Version;

        Assert.Equal("payment.forbidden", (await Payments.VoidAsync(posted.Id, version, "Entered twice", _ct)).Errors[0].Code);
        _host.User.Permissions.Add(Permissions.Finance.PaymentsVoid);
        Assert.Equal("payment.reason", (await Payments.VoidAsync(posted.Id, version, "  ", _ct)).Errors[0].Code);
        Assert.Equal("payment.changed", (await Payments.VoidAsync(posted.Id, Guid.NewGuid(), "Entered twice", _ct)).Errors[0].Code);
        Assert.True((await Payments.VoidAsync(posted.Id, version, "Entered twice", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var details = (await Payments.GetAsync(posted.Id, _ct))!;
        Assert.Equal((PaymentStatus.Voided, "Entered twice"), (details.Status, details.VoidReason));
        Assert.Equal(1000m, await Payments.ReceiptOutstandingAsync(receipt, _ct));
        Assert.Equal("payment.voided", (await Payments.VoidAsync(posted.Id, details.Version, "Again", _ct)).Errors[0].Code);
        Assert.Empty(await Payments.FindReceiptMismatchesAsync(_ct));

        // The voided bKash/cash payment no longer blocks paying the receipt in full.
        await PostAsync(ToSupplier(_supplier, 1000m, (receipt, 1000m)) with { PaymentMethodId = _cash });
    }

    [Fact]
    public async Task Inside_the_callers_transaction_nothing_is_kept_if_the_caller_rolls_back()
    {
        var receipt = await ReceiptAsync(1000m);

        await using (var transaction = await _host.Db.Database.BeginTransactionAsync(_ct))
        {
            Assert.True((await Payments.PostAsync(ToSupplier(_supplier, 400m, (receipt, 400m)) with { PaymentMethodId = _cash }, _ct)).IsSuccess);
            await transaction.RollbackAsync(_ct);
        }

        _host.Db.ChangeTracker.Clear();
        Assert.Empty(await _host.Db.Payments.ToListAsync(_ct));
        Assert.Equal(1000m, await Payments.ReceiptOutstandingAsync(receipt, _ct));
    }

    [Fact]
    public async Task A_payment_is_a_financial_record_that_cannot_be_deleted()
    {
        var receipt = await ReceiptAsync(1000m);
        var posted = await PostAsync(ToSupplier(_supplier, 100m, (receipt, 100m)) with { PaymentMethodId = _cash });

        _host.Db.Payments.Remove(await _host.Db.Payments.SingleAsync(p => p.Id == posted.Id, _ct));
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => _host.Db.SaveChangesAsync(_ct));
    }
}
