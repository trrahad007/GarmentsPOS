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

/// <summary>Sale cancellation (POS-06): stock back, every payment refunded the way it came, nothing deleted.</summary>
public sealed class SaleCancellationServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _tshirt;   // ৳500, 10 in stock at ৳300 cost
    private int _polo;     // ৳800, 10 in stock at ৳450 cost
    private int _cash;
    private int _bkash;
    private int _cashierSession;
    private int _managerRegister;
    private (int Employee, string User) _cashier;
    private (int Employee, string User) _manager;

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
        var opening = _host.Scope.ServiceProvider.GetRequiredService<OpeningStockService>();
        Assert.True((await opening.PostAsync(new OpeningStockInput(main, [new(_tshirt, 10, 300m), new(_polo, 10, 450m)]), _ct)).IsSuccess);
        _cash = await _host.Db.PaymentMethods.Where(x => x.Code == "CASH").Select(x => x.Id).SingleAsync(_ct);
        _bkash = await _host.Db.PaymentMethods.Where(x => x.Code == "BKASH").Select(x => x.Id).SingleAsync(_ct);

        _cashier = await StaffAsync("cashier", "Farzana Akter", Roles.SalesEmployee);
        _manager = await StaffAsync("manager", "Nusrat Jahan", Roles.Manager);
        var registers = await _host.Db.CashRegisters.OrderBy(r => r.Name).Select(r => r.Id).ToListAsync(_ct);
        _managerRegister = registers[1];
        ActAs(_cashier, Roles.SalesEmployee);
        _cashierSession = (await Registers.OpenAsync(registers[0], 1000m, null, _ct)).Value;
        _host.Db.ChangeTracker.Clear();
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private SaleCancellationService Cancellations => _host.Scope.ServiceProvider.GetRequiredService<SaleCancellationService>();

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

    private async Task ManagerWithOpenRegisterAsync()
    {
        ActAs(_manager, Roles.Manager);
        Assert.True((await Registers.OpenAsync(_managerRegister, 500m, null, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
    }

    private async Task CloseCashierRegisterAsync()
    {
        ActAs(_cashier, Roles.SalesEmployee);
        var session = (await Registers.MyOpenSessionAsync(_ct))!;
        Assert.True((await Registers.CloseAsync(session.Id, session.Version, session.Cash.ExpectedCash, null, null, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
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

    private Task<Sale> SaleAsync(int id) => _host.Db.Sales.AsNoTracking().SingleAsync(s => s.Id == id, _ct);

    private async Task<Outcome> CancelAsync(int saleId, string? reason = "Customer changed their mind")
    {
        var version = (await SaleAsync(saleId)).Version;
        var result = await Cancellations.CancelAsync(saleId, version, reason, _ct);
        _host.Db.ChangeTracker.Clear();
        return new Outcome(result.IsSuccess, result.IsFailure ? result.Errors[0].Code : null, result.IsFailure ? result.Errors[0].Message : null);
    }

    private sealed record Outcome(bool Ok, string? Code, string? Message);

    private Task<int> OnHandAsync(int variant) =>
        _host.Db.StockBalances.AsNoTracking().Where(b => b.VariantId == variant).Select(b => b.QuantityOnHand).SingleAsync(_ct);

    [Fact]
    public async Task Cancelling_a_cash_sale_returns_the_stock_and_pays_the_cash_back_from_the_register_that_took_it()
    {
        var saleId = await SellAsync([new(_tshirt, 2), new(_polo, 1)], new Tender(_cash, 2000m)); // ৳1,800, ৳200 change
        await ManagerWithOpenRegisterAsync();

        var plan = await Cancellations.PlanAsync(saleId, _ct);
        Assert.NotNull(plan);
        Assert.True(plan.CanCancel, plan.Blocker);
        Assert.Equal(1800m, plan.CashRefund);

        var result = await CancelAsync(saleId);

        Assert.True(result.Ok, result.Message);
        var sale = await SaleAsync(saleId);
        Assert.Equal((SaleStatus.Cancelled, 0m, 0m, "Customer changed their mind", _manager.User),
            (sale.Status, sale.PaidAmount, sale.DueAmount, sale.CancellationReason, sale.CancelledById));
        Assert.Equal((10, 10), (await OnHandAsync(_tshirt), await OnHandAsync(_polo)));
        var back = await _host.Db.StockTransactions.AsNoTracking().Where(t => t.TransactionType == StockTransactionType.SaleCancellation)
            .OrderBy(t => t.VariantId).Select(t => new { t.VariantId, Quantity = t.QuantityChange, t.SourceId }).ToListAsync(_ct);
        Assert.Equal([(_tshirt, 2, (int?)saleId), (_polo, 1, (int?)saleId)], back.Select(t => (t.VariantId, t.Quantity, t.SourceId)));
        Assert.Equal(300m, await _host.Db.ProductVariants.Where(v => v.Id == _tshirt).Select(v => v.AverageCost).SingleAsync(_ct));

        var refund = await _host.Db.Payments.AsNoTracking().Include(p => p.Allocations).SingleAsync(p => p.Direction == PaymentDirection.Outbound, _ct);
        Assert.Equal((1800m, _cash, saleId), (refund.Amount, refund.PaymentMethodId, refund.Allocations.Single().SaleId));
        Assert.Equal(_cashierSession, refund.CashRegisterSessionId); // the cash is in that drawer
        Assert.Equal(500m, (await Registers.MyOpenSessionAsync(_ct))!.Cash.ExpectedCash); // the manager's drawer is untouched
        ActAs(_cashier, Roles.SalesEmployee);
        Assert.Equal(1000m, (await Registers.MyOpenSessionAsync(_ct))!.Cash.ExpectedCash); // float + ৳1,800 taken − ৳1,800 paid back
        Assert.Empty(await _host.Scope.ServiceProvider.GetRequiredService<PaymentService>().FindReceiptMismatchesAsync(_ct));
    }

    [Fact]
    public async Task When_the_sales_register_is_closed_the_cash_comes_from_the_managers_own_register()
    {
        var saleId = await SellAsync([new(_tshirt, 1)], new Tender(_cash, 500m));
        await CloseCashierRegisterAsync();
        await ManagerWithOpenRegisterAsync(); // ৳500 float

        Assert.True((await CancelAsync(saleId)).Ok);

        var refund = await _host.Db.Payments.AsNoTracking().SingleAsync(p => p.Direction == PaymentDirection.Outbound, _ct);
        Assert.NotEqual(_cashierSession, refund.CashRegisterSessionId);
        Assert.Equal(0m, (await Registers.MyOpenSessionAsync(_ct))!.Cash.ExpectedCash);
    }

    [Fact]
    public async Task A_drawer_never_pays_out_more_cash_than_it_holds()
    {
        var saleId = await SellAsync([new(_polo, 1)], new Tender(_cash, 800m));
        await CloseCashierRegisterAsync();
        await ManagerWithOpenRegisterAsync(); // ৳500 float, ৳800 to pay back

        var result = await CancelAsync(saleId);

        Assert.Equal(SaleCancellationErrors.NotEnoughCash, result.Code);
        Assert.Equal(SaleStatus.Completed, (await SaleAsync(saleId)).Status);
    }

    [Fact]
    public async Task A_cash_refund_needs_an_open_register()
    {
        var saleId = await SellAsync([new(_tshirt, 1)], new Tender(_cash, 500m));
        await CloseCashierRegisterAsync();
        ActAs(_manager, Roles.Manager);

        Assert.False((await Cancellations.PlanAsync(saleId, _ct))!.CanCancel);
        var result = await CancelAsync(saleId);

        Assert.Equal(SaleCancellationErrors.NoRegister, result.Code);
        Assert.Equal(SaleStatus.Completed, (await SaleAsync(saleId)).Status);
        Assert.Equal(9, await OnHandAsync(_tshirt));
    }

    [Fact]
    public async Task Card_and_mobile_money_go_back_the_same_way_without_a_register()
    {
        var saleId = await SellAsync([new(_polo, 1)], new Tender(_bkash, 800m, "TRX777"));
        ActAs(_manager, Roles.Manager); // no register open: nothing is paid out in cash

        Assert.True((await CancelAsync(saleId)).Ok);

        var refund = await _host.Db.Payments.AsNoTracking().SingleAsync(p => p.Direction == PaymentDirection.Outbound, _ct);
        Assert.Equal((_bkash, 800m, (int?)null), (refund.PaymentMethodId, refund.Amount, refund.CashRegisterSessionId));
        Assert.StartsWith("Refund of PAY-", refund.TransactionReference, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_credit_sale_is_cancelled_without_refunds_and_frees_the_customers_credit()
    {
        var customer = new Customer { CustomerCode = "CUS-0001", FullName = "Ayesha Siddiqua", Phone = "01712345678", PhoneKey = ContactFormat.PhoneKey("01712345678"), CreditLimit = 1000m };
        _host.Db.Customers.Add(customer);
        await _host.Db.SaveChangesAsync(_ct);
        var saleId = await SellAsync(new CheckoutRequest(Guid.NewGuid(), [new(_polo, 1)], [], CustomerId: customer.Id));
        ActAs(_manager, Roles.Manager);

        Assert.Empty((await Cancellations.PlanAsync(saleId, _ct))!.Refunds);
        Assert.True((await CancelAsync(saleId)).Ok);

        Assert.Equal(0m, (await SaleAsync(saleId)).DueAmount);
        Assert.Empty(await _host.Db.Payments.ToListAsync(_ct));
        await SellAsync(new CheckoutRequest(Guid.NewGuid(), [new(_polo, 1)], [], CustomerId: customer.Id)); // within the limit again
    }

    [Fact]
    public async Task Salespeople_cannot_cancel()
    {
        var saleId = await SellAsync([new(_tshirt, 1)], new Tender(_cash, 500m));

        Assert.Null(await Cancellations.PlanAsync(saleId, _ct));
        Assert.Equal(SaleCancellationErrors.Forbidden, (await CancelAsync(saleId)).Code);
        Assert.Equal(SaleStatus.Completed, (await SaleAsync(saleId)).Status);
    }

    [Fact]
    public async Task A_reason_and_the_current_version_are_required_and_a_sale_is_cancelled_once()
    {
        var saleId = await SellAsync([new(_polo, 1)], new Tender(_bkash, 800m, "TRX1"));
        ActAs(_manager, Roles.Manager);

        Assert.Equal("sale.cancel_reason", (await CancelAsync(saleId, "  ")).Code);
        Assert.Equal("sale.changed", (await Cancellations.CancelAsync(saleId, Guid.NewGuid(), "Wrong item", _ct)).Errors[0].Code);
        _host.Db.ChangeTracker.Clear();
        Assert.True((await CancelAsync(saleId)).Ok);
        Assert.Equal("sale.cancel_not_allowed", (await CancelAsync(saleId)).Code);
        Assert.Single(await _host.Db.Payments.Where(p => p.Direction == PaymentDirection.Outbound).ToListAsync(_ct));
    }

    [Fact]
    public async Task Only_todays_sales_can_be_cancelled_unless_the_setting_allows_older_ones()
    {
        var saleId = await SellAsync([new(_polo, 1)], new Tender(_bkash, 800m, "TRX2"));
        await _host.Db.Sales.Where(s => s.Id == saleId).ExecuteUpdateAsync(s => s.SetProperty(x => x.BusinessDate, x => x.BusinessDate.AddDays(-1)), _ct);
        ActAs(_manager, Roles.Manager);

        var refused = await CancelAsync(saleId);
        Assert.Equal("sale.cancel_not_allowed", refused.Code);
        Assert.Contains("use a return", refused.Message, StringComparison.Ordinal);

        _host.Db.Settings.Add(new Setting { Key = SaleCancellationService.SameDayOnly, Value = "false" });
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.ChangeTracker.Clear();
        Assert.True((await CancelAsync(saleId)).Ok);
    }

    [Fact]
    public async Task A_sale_with_returns_cannot_be_cancelled()
    {
        var saleId = await SellAsync([new(_polo, 2)], new Tender(_bkash, 1600m, "TRX3"));
        await _host.Db.SaleLines.Where(l => l.SaleId == saleId).ExecuteUpdateAsync(s => s.SetProperty(l => l.QuantityReturned, 1), _ct);
        ActAs(_manager, Roles.Manager);

        Assert.Equal("sale.cancel_not_allowed", (await CancelAsync(saleId)).Code);
    }

    [Fact]
    public async Task Payments_of_a_cancelled_sale_cannot_be_voided_or_topped_up()
    {
        var saleId = await SellAsync([new(_polo, 1)], new Tender(_bkash, 800m, "TRX4"));
        ActAs(_manager, Roles.Manager);
        Assert.True((await CancelAsync(saleId)).Ok);
        var payments = _host.Scope.ServiceProvider.GetRequiredService<PaymentService>();
        var original = await _host.Db.Payments.AsNoTracking().SingleAsync(p => p.Direction == PaymentDirection.Inbound, _ct);

        var voided = await payments.VoidAsync(original.Id, original.Version, "Entered twice", _ct);
        Assert.Equal("payment.sale_cancelled", voided.Errors[0].Code);

        var more = await payments.PostAsync(new PaymentRequest(PaymentDirection.Inbound, _bkash, 100m,
            [new AllocationRequest(AllocationTarget.Sale, saleId, 100m)], "TRX5"), _ct);
        Assert.Equal("payment.over_settled", more.Errors[0].Code);
    }
}
