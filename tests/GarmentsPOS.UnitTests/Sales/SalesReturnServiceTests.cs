using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Common.Validation;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Sales;

/// <summary>Sales returns (RET-01): returnable quantities, server refunds, due first, approval rules, stock and money.</summary>
public sealed class SalesReturnServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _tshirt;   // ৳500, 20 in stock at ৳300 cost
    private int _polo;     // ৳800, 20 in stock at ৳450 cost
    private int _cash;
    private int _bkash;
    private int _damaged;
    private int _customer;
    private (int Employee, string User) _cashier;
    private (int Employee, string User) _manager;
    private (int Employee, string User) _manager2;
    private int _secondRegister;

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
        _damaged = await _host.Db.RejectionReasons.OrderBy(r => r.SortOrder).Select(r => r.Id).FirstAsync(_ct);
        var customer = new Customer { CustomerCode = "CUS-0001", FullName = "Ayesha Siddiqua", Phone = "01712345678", PhoneKey = ContactFormat.PhoneKey("01712345678"), CreditLimit = 5000m };
        _host.Db.Customers.Add(customer);
        await _host.Db.SaveChangesAsync(_ct);
        _customer = customer.Id;

        _cashier = await StaffAsync("cashier", "Farzana Akter", Roles.SalesEmployee);
        _manager = await StaffAsync("manager", "Nusrat Jahan", Roles.Manager);
        _manager2 = await StaffAsync("manager2", "Kamal Hossain", Roles.Manager);
        var registers = await _host.Db.CashRegisters.OrderBy(r => r.Name).Select(r => r.Id).ToListAsync(_ct);
        _secondRegister = registers[1];
        ActAs(_cashier, Roles.SalesEmployee);
        Assert.True((await Registers.OpenAsync(registers[0], 2000m, null, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private SalesReturnService Returns => _host.Scope.ServiceProvider.GetRequiredService<SalesReturnService>();

    private CashRegisterService Registers => _host.Scope.ServiceProvider.GetRequiredService<CashRegisterService>();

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

    private async Task<int> SellAsync(CheckoutRequest request)
    {
        ActAs(_cashier, Roles.SalesEmployee);
        var result = await _host.Scope.ServiceProvider.GetRequiredService<CheckoutService>().CheckoutAsync(request, _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        _host.Db.ChangeTracker.Clear();
        return result.Value.SaleId;
    }

    private Task<int> SellAsync(IReadOnlyList<CartLine> lines, params Tender[] tenders) => SellAsync(new CheckoutRequest(Guid.NewGuid(), lines, tenders));

    private Task<List<SaleLine>> LinesAsync(int saleId) => _host.Db.SaleLines.AsNoTracking().Where(l => l.SaleId == saleId).OrderBy(l => l.Id).ToListAsync(_ct);

    private async Task<SalesReturnCreated> ReturnAsync(int saleId, params ReturnLineRequest[] lines)
    {
        var result = await Returns.CreateAsync(new SalesReturnRequest(saleId, lines, "Wrong size", _cash), _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        _host.Db.ChangeTracker.Clear();
        return result.Value;
    }

    private async Task<string> RefusedAsync(SalesReturnRequest request)
    {
        var result = await Returns.CreateAsync(request, _ct);
        Assert.True(result.IsFailure);
        _host.Db.ChangeTracker.Clear();
        return result.Errors[0].Code;
    }

    private Task<int> OnHandAsync(int variant) =>
        _host.Db.StockBalances.AsNoTracking().Where(b => b.VariantId == variant).Select(b => b.QuantityOnHand).SingleAsync(_ct);

    private async Task AssertNoMismatchesAsync() =>
        Assert.Empty(await _host.Scope.ServiceProvider.GetRequiredService<PaymentService>().FindReceiptMismatchesAsync(_ct));

    private Task MoveSaleBackAsync(int saleId, int days) =>
        _host.Db.Sales.Where(s => s.Id == saleId).ExecuteUpdateAsync(s => s.SetProperty(x => x.BusinessDate, x => x.BusinessDate.AddDays(-days)), _ct);

    [Fact]
    public async Task A_return_in_the_window_completes_at_once_with_stock_back_and_cash_paid_out()
    {
        var saleId = await SellAsync([new(_tshirt, 2), new(_polo, 1)], new Tender(_cash, 1800m));
        var tee = (await LinesAsync(saleId))[0];

        var created = await ReturnAsync(saleId, new ReturnLineRequest(tee.Id, 1, ReturnCondition.Resellable));

        Assert.Equal((SalesReturnStatus.Completed, 500m, 500m), (created.Status, created.RefundTotal, created.MoneyRefund));
        Assert.Matches(@"^SR-\d{4}-000001$", created.ReturnNumber);
        Assert.Equal(19, await OnHandAsync(_tshirt));
        Assert.Equal(1, (await LinesAsync(saleId))[0].QuantityReturned);
        var ledger = await _host.Db.StockTransactions.AsNoTracking().SingleAsync(t => t.TransactionType == StockTransactionType.SalesReturn, _ct);
        Assert.Equal((1, (int?)created.Id), (ledger.QuantityChange, ledger.SourceId));
        var refund = await _host.Db.Payments.AsNoTracking().Include(p => p.Allocations).SingleAsync(p => p.Direction == PaymentDirection.Outbound, _ct);
        Assert.Equal((500m, created.Id), (refund.Amount, refund.Allocations.Single().SalesReturnId!.Value));
        Assert.Equal(2000m + 1800m - 500m, (await Registers.MyOpenSessionAsync(_ct))!.Cash.ExpectedCash);
        var sale = await _host.Db.Sales.AsNoTracking().SingleAsync(s => s.Id == saleId, _ct);
        Assert.Equal((500m, 0m, 1800m, 0m), (sale.ReturnedAmount, sale.DueReducedByReturns, sale.PaidAmount, sale.DueAmount));
        await AssertNoMismatchesAsync();
    }

    [Fact]
    public async Task Refunds_use_the_price_after_discounts_and_returning_everything_refunds_exactly_the_total()
    {
        // 3 tees at ৳500 with ৳100 off the invoice: ৳1,400, so each tee is worth ৳466.6667.
        var saleId = await SellAsync(new CheckoutRequest(Guid.NewGuid(), [new(_tshirt, 3)], [new Tender(_cash, 1400m)],
            new Discount(DiscountKind.Amount, 100m)));
        var line = (await LinesAsync(saleId))[0];

        var first = await ReturnAsync(saleId, new ReturnLineRequest(line.Id, 1, ReturnCondition.Resellable));
        var rest = await ReturnAsync(saleId, new ReturnLineRequest(line.Id, 2, ReturnCondition.Resellable));

        Assert.Equal((466.67m, 933.33m), (first.RefundTotal, rest.RefundTotal));
        Assert.Equal(1400m, first.RefundTotal + rest.RefundTotal);
        Assert.Equal("return.quantity", await RefusedAsync(new SalesReturnRequest(saleId, [new(line.Id, 1, ReturnCondition.Resellable)], "Again", _cash)));
    }

    [Fact]
    public async Task A_refund_first_reduces_what_is_still_due_and_only_the_rest_is_paid_back()
    {
        var saleId = await SellAsync(new CheckoutRequest(Guid.NewGuid(), [new(_polo, 1)], [new Tender(_cash, 300m)], CustomerId: _customer)); // ৳500 due
        var polo = (await LinesAsync(saleId))[0];

        var created = await ReturnAsync(saleId, new ReturnLineRequest(polo.Id, 1, ReturnCondition.Resellable));

        Assert.Equal((800m, 300m), (created.RefundTotal, created.MoneyRefund));
        var sale = await _host.Db.Sales.AsNoTracking().SingleAsync(s => s.Id == saleId, _ct);
        Assert.Equal((0m, 500m, 300m), (sale.DueAmount, sale.DueReducedByReturns, sale.PaidAmount));
        await AssertNoMismatchesAsync();
        var statement = await _host.Scope.ServiceProvider.GetRequiredService<CustomerAccountService>().StatementAsync(_customer, null, null, _ct);
        Assert.Equal(0m, statement!.ClosingBalance);
        Assert.Contains(statement.Entries, e => e.Kind == StatementEntryKind.Return && e.Credit == 800m);
    }

    [Fact]
    public async Task Damaged_goods_are_held_as_rejections_and_never_go_back_into_stock()
    {
        var saleId = await SellAsync([new(_polo, 2)], new Tender(_cash, 1600m));
        var polo = (await LinesAsync(saleId))[0];

        Assert.Equal("return.damage_reason", await RefusedAsync(new SalesReturnRequest(saleId, [new(polo.Id, 1, ReturnCondition.Damaged)], "Torn", _cash)));
        await ReturnAsync(saleId, new ReturnLineRequest(polo.Id, 1, ReturnCondition.Damaged, _damaged));

        Assert.Equal(18, await OnHandAsync(_polo));
        var rejection = await _host.Db.Rejections.AsNoTracking().SingleAsync(_ct);
        Assert.Equal((RejectionSource.SalesReturn, 1, _polo), (rejection.SourceType, rejection.Quantity, rejection.VariantId));
    }

    [Fact]
    public async Task The_request_is_checked_before_anything_is_saved()
    {
        var saleId = await SellAsync([new(_tshirt, 1)], new Tender(_cash, 500m));
        var tee = (await LinesAsync(saleId))[0];

        Assert.Equal("return.reason", await RefusedAsync(new SalesReturnRequest(saleId, [new(tee.Id, 1, ReturnCondition.Resellable)], " ", _cash)));
        Assert.Equal("return.lines", await RefusedAsync(new SalesReturnRequest(saleId, [new(tee.Id, 0, ReturnCondition.Resellable)], "Size", _cash)));
        Assert.Equal("return.lines", await RefusedAsync(new SalesReturnRequest(saleId, [new(tee.Id, 1, ReturnCondition.Resellable), new(tee.Id, 1, ReturnCondition.Resellable)], "Size", _cash)));
        Assert.Equal("return.quantity", await RefusedAsync(new SalesReturnRequest(saleId, [new(tee.Id, 2, ReturnCondition.Resellable)], "Size", _cash)));
        Assert.Equal("return.refund_method", await RefusedAsync(new SalesReturnRequest(saleId, [new(tee.Id, 1, ReturnCondition.Resellable)], "Size")));
        Assert.Equal("payment.reference", await RefusedAsync(new SalesReturnRequest(saleId, [new(tee.Id, 1, ReturnCondition.Resellable)], "Size", _bkash)));
        Assert.Empty(await _host.Db.SalesReturns.ToListAsync(_ct));
        Assert.Equal(19, await OnHandAsync(_tshirt));
    }

    [Fact]
    public async Task Outside_the_window_a_return_waits_for_another_manager_and_reserves_its_items()
    {
        var saleId = await SellAsync([new(_polo, 2)], new Tender(_cash, 1600m));
        await MoveSaleBackAsync(saleId, 10);
        var polo = (await LinesAsync(saleId))[0];

        var created = await ReturnAsync(saleId, new ReturnLineRequest(polo.Id, 1, ReturnCondition.Resellable));

        Assert.Equal(SalesReturnStatus.PendingApproval, created.Status);
        Assert.Equal(18, await OnHandAsync(_polo));
        Assert.Empty(await _host.Db.Payments.Where(p => p.Direction == PaymentDirection.Outbound).ToListAsync(_ct));
        Assert.Contains(await _host.Db.Notifications.AsNoTracking().Select(n => n.Title).ToListAsync(_ct), t => t.Contains(created.ReturnNumber, StringComparison.Ordinal));
        Assert.Equal(1, (await Returns.GetReturnableAsync(saleId, _ct))!.Lines[0].Pending);
        Assert.Equal("return.quantity", await RefusedAsync(new SalesReturnRequest(saleId, [new(polo.Id, 2, ReturnCondition.Resellable)], "Size", _cash)));
        var version = (await Returns.GetAsync(created.Id, _ct))!.Version;

        // The salesperson can't approve; the approving manager pays cash from their own open register.
        Assert.Equal(SalesReturnErrors.Forbidden, (await Returns.ApproveAsync(created.Id, version, _ct)).Errors[0].Code);
        ActAs(_manager, Roles.Manager);
        Assert.Equal(SalesReturnErrors.NoRegister, (await Returns.ApproveAsync(created.Id, version, _ct)).Errors[0].Code);
        _host.Db.ChangeTracker.Clear();
        Assert.True((await Registers.OpenAsync(_secondRegister, 1000m, null, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.True((await Returns.ApproveAsync(created.Id, version, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var details = await Returns.GetAsync(created.Id, _ct);
        Assert.Equal((SalesReturnStatus.Completed, "Nusrat Jahan", 800m), (details!.Status, details.ApprovedBy, details.MoneyRefund));
        Assert.Equal(19, await OnHandAsync(_polo));
        Assert.Equal(200m, (await Registers.MyOpenSessionAsync(_ct))!.Cash.ExpectedCash);
        await AssertNoMismatchesAsync();
    }

    [Fact]
    public async Task Nobody_decides_their_own_return_and_a_rejected_return_frees_its_items()
    {
        var saleId = await SellAsync([new(_polo, 1)], new Tender(_cash, 800m));
        await MoveSaleBackAsync(saleId, 10);
        ActAs(_manager, Roles.Manager);
        var created = await ReturnAsync(saleId, new ReturnLineRequest((await LinesAsync(saleId))[0].Id, 1, ReturnCondition.Resellable));
        var version = (await Returns.GetAsync(created.Id, _ct))!.Version;

        Assert.False((await Returns.GetAsync(created.Id, _ct))!.CanDecide);
        Assert.Equal(SalesReturnErrors.SelfApproval, (await Returns.ApproveAsync(created.Id, version, _ct)).Errors[0].Code);
        ActAs(_manager2, Roles.Manager);
        Assert.Equal("return.reject_reason", (await Returns.RejectAsync(created.Id, version, "", _ct)).Errors[0].Code);
        Assert.True((await Returns.RejectAsync(created.Id, version, "Worn, not a fault", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        Assert.Equal(SalesReturnStatus.Rejected, (await Returns.GetAsync(created.Id, _ct))!.Status);
        Assert.Equal(0, (await Returns.GetReturnableAsync(saleId, _ct))!.Lines[0].Pending);
        Assert.Equal("return.decided", (await Returns.ApproveAsync(created.Id, version, _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task A_refund_above_the_limit_waits_for_approval()
    {
        _host.Db.Settings.Add(new Setting { Key = AppSettings.ReturnAutoApproveLimit, Value = "600" });
        await _host.Db.SaveChangesAsync(_ct);
        var saleId = await SellAsync([new(_polo, 1)], new Tender(_cash, 800m));

        var created = await ReturnAsync(saleId, new ReturnLineRequest((await LinesAsync(saleId))[0].Id, 1, ReturnCondition.Resellable));

        Assert.Equal(SalesReturnStatus.PendingApproval, created.Status);
    }

    [Fact]
    public async Task Cancelled_sales_take_no_returns_and_a_sale_with_a_return_cannot_be_cancelled()
    {
        var returned = await SellAsync([new(_polo, 1)], new Tender(_bkash, 800m, "TRX1"));
        await ReturnAsync(returned, new ReturnLineRequest((await LinesAsync(returned))[0].Id, 1, ReturnCondition.Resellable));
        ActAs(_manager, Roles.Manager);
        var plan = await _host.Scope.ServiceProvider.GetRequiredService<SaleCancellationService>().PlanAsync(returned, _ct);
        Assert.False(plan!.CanCancel);

        var cancelled = await SellAsync([new(_tshirt, 1)], new Tender(_bkash, 500m, "TRX2"));
        ActAs(_manager, Roles.Manager);
        var version = await _host.Db.Sales.Where(s => s.Id == cancelled).Select(s => s.Version).SingleAsync(_ct);
        Assert.True((await _host.Scope.ServiceProvider.GetRequiredService<SaleCancellationService>().CancelAsync(cancelled, version, "Mistake", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.Equal("return.sale", await RefusedAsync(new SalesReturnRequest(cancelled, [new((await LinesAsync(cancelled))[0].Id, 1, ReturnCondition.Resellable)], "Size", _cash)));
    }

    [Fact]
    public async Task Salespeople_see_the_returns_they_took_and_managers_see_all()
    {
        var saleId = await SellAsync([new(_tshirt, 2)], new Tender(_cash, 1000m));
        var line = (await LinesAsync(saleId))[0].Id;
        var mine = await ReturnAsync(saleId, new ReturnLineRequest(line, 1, ReturnCondition.Resellable));
        ActAs(_manager, Roles.Manager);
        Assert.True((await Registers.OpenAsync(_secondRegister, 1000m, null, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        var theirs = await ReturnAsync(saleId, new ReturnLineRequest(line, 1, ReturnCondition.Resellable));

        Assert.Equal(2, (await Returns.ListAsync(new SalesReturnQuery(), _ct)).TotalCount);
        ActAs(_cashier, Roles.SalesEmployee);
        Assert.Equal([mine.Id], (await Returns.ListAsync(new SalesReturnQuery(), _ct)).Items.Select(r => r.Id));
        Assert.Null(await Returns.GetAsync(theirs.Id, _ct));
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(Roles.InventoryOfficer));
        Assert.Null(await Returns.GetReturnableAsync(saleId, _ct));
        Assert.Equal(SalesReturnErrors.Forbidden, await RefusedAsync(new SalesReturnRequest(saleId, [new(line, 1, ReturnCondition.Resellable)], "Size", _cash)));
    }
}
