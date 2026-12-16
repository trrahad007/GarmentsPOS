using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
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

/// <summary>Checkout (POS-04): server prices, stock, tenders, change, credit, discount approval and repeat submits.</summary>
public sealed class CheckoutServiceTests : IAsyncLifetime
{
    private const string Password = "Garments2026";
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _tshirt;   // ৳500, 10 in stock at ৳300 cost
    private int _polo;     // ৳800, 2 in stock at ৳450 cost
    private int _cash;
    private int _bkash;
    private int _main;
    private int _session;
    private int _employee;
    private string _cashierUser = "";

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
        _main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        var opening = _host.Scope.ServiceProvider.GetRequiredService<OpeningStockService>();
        Assert.True((await opening.PostAsync(new OpeningStockInput(_main, [new(_tshirt, 10, 300m), new(_polo, 2, 450m)]), _ct)).IsSuccess);
        _cash = await _host.Db.PaymentMethods.Where(x => x.Code == "CASH").Select(x => x.Id).SingleAsync(_ct);
        _bkash = await _host.Db.PaymentMethods.Where(x => x.Code == "BKASH").Select(x => x.Id).SingleAsync(_ct);

        (_employee, _cashierUser) = await StaffAsync("cashier", "Farzana Akter", Roles.SalesEmployee);
        await StaffAsync("manager", "Nusrat Jahan", Roles.Manager);
        ActAsCashier();
        var register = await _host.Db.CashRegisters.OrderBy(r => r.Name).Select(r => r.Id).FirstAsync(_ct);
        _session = (await _host.Scope.ServiceProvider.GetRequiredService<CashRegisterService>().OpenAsync(register, 1000m, null, _ct)).Value;
        _host.Db.ChangeTracker.Clear();
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private CheckoutService Checkout => _host.Scope.ServiceProvider.GetRequiredService<CheckoutService>();

    private async Task<(int EmployeeId, string UserId)> StaffAsync(string userName, string name, string role)
    {
        var employee = new Employee { EmployeeCode = "EMP-" + userName, FullName = name, Designation = role };
        _host.Db.Employees.Add(employee);
        await _host.Db.SaveChangesAsync(_ct);
        var user = new ApplicationUser { UserName = userName, Email = userName + "@shop.test", FullName = name, IsActive = true, EmployeeId = employee.Id };
        Assert.True((await _host.Users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await _host.Users.AddToRoleAsync(user, role)).Succeeded);
        return (employee.Id, user.Id);
    }

    private void ActAsCashier()
    {
        _host.User.UserId = _cashierUser;
        _host.User.EmployeeId = _employee;
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(Roles.SalesEmployee));
    }

    private async Task<int> CustomerAsync(decimal creditLimit)
    {
        var customer = new Customer { CustomerCode = "CUS-" + Guid.NewGuid().ToString("N")[..6], FullName = "Ayesha Siddiqua", CreditLimit = creditLimit };
        _host.Db.Customers.Add(customer);
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.ChangeTracker.Clear();
        return customer.Id;
    }

    private static CheckoutRequest Request(IReadOnlyList<CartLine> lines, params Tender[] tenders) => new(Guid.NewGuid(), lines, tenders);

    private async Task<CheckoutResult> SellAsync(CheckoutRequest request)
    {
        var result = await Checkout.CheckoutAsync(request, _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        _host.Db.ChangeTracker.Clear();
        return result.Value;
    }

    private async Task<string> RefusedAsync(CheckoutRequest request)
    {
        var result = await Checkout.CheckoutAsync(request, _ct);
        Assert.True(result.IsFailure);
        _host.Db.ChangeTracker.Clear();
        return result.Errors[0].Code;
    }

    private Task<int> OnHandAsync(int variant) =>
        _host.Db.StockBalances.AsNoTracking().Where(b => b.VariantId == variant && b.WarehouseId == _main).Select(b => b.QuantityOnHand).SingleAsync(_ct);

    [Fact]
    public async Task A_cash_sale_takes_stock_records_cost_and_returns_change()
    {
        // 2 × ৳500 + 1 × ৳800 = ৳1,800; ৳2,000 handed over → ৳200 change.
        var result = await SellAsync(Request([new(_tshirt, 2), new(_polo, 1)], new Tender(_cash, 2000m)));

        Assert.Matches(@"^INV-\d{4}-000001$", result.InvoiceNumber);
        Assert.Equal((1800m, 1800m, 0m, 200m, false), (result.GrandTotal, result.Paid, result.Due, result.Change, result.WasRepeat));
        Assert.Equal((8, 1), (await OnHandAsync(_tshirt), await OnHandAsync(_polo)));
        var sale = await _host.Db.Sales.AsNoTracking().Include(s => s.Lines).SingleAsync(_ct);
        Assert.Equal((_employee, _session, _main, (int?)null), (sale.SalespersonId, sale.CashRegisterSessionId, sale.WarehouseId, sale.CustomerId));
        Assert.Equal(200m, sale.ChangeGiven); // kept for the receipt; the cash payment records only the ৳1,800 kept
        Assert.Equal(300m, sale.Lines.Single(l => l.VariantId == _tshirt).UnitCost);
        var ledger = await _host.Db.StockTransactions.AsNoTracking().Where(t => t.TransactionType == StockTransactionType.Sale).ToListAsync(_ct);
        Assert.Equal(2, ledger.Count);
        Assert.All(ledger, t => Assert.Equal((StockSourceType.Sale, (int?)sale.Id), (t.SourceType, t.SourceId)));
        var payment = await _host.Db.Payments.AsNoTracking().Include(p => p.Allocations).SingleAsync(_ct);
        Assert.Equal((PaymentDirection.Inbound, 1800m, (int?)_session, (int?)sale.Id), (payment.Direction, payment.Amount, payment.CashRegisterSessionId, payment.Allocations.Single().SaleId));

        var register = await _host.Scope.ServiceProvider.GetRequiredService<CashRegisterService>().MyOpenSessionAsync(_ct);
        Assert.Equal(2800m, register!.Cash.ExpectedCash); // ৳1,000 float + ৳1,800 taken (the change went back)
    }

    [Fact]
    public async Task Cash_and_bKash_together_make_two_payments()
    {
        var result = await SellAsync(Request([new(_tshirt, 3)], new Tender(_cash, 500m), new Tender(_bkash, 1000m, "8XK2P0QZ")));

        Assert.Equal((1500m, 1500m, 0m, 0m), (result.GrandTotal, result.Paid, result.Due, result.Change));
        var payments = await _host.Db.Payments.AsNoTracking().OrderBy(p => p.Amount).Select(p => new { p.PaymentMethodId, p.Amount, p.TransactionReference }).ToListAsync(_ct);
        Assert.Equal([(_cash, 500m, (string?)null), (_bkash, 1000m, "8XK2P0QZ")], payments.Select(p => (p.PaymentMethodId, p.Amount, p.TransactionReference)));
    }

    [Fact]
    public async Task Only_cash_gives_change_and_mobile_money_needs_its_reference()
    {
        Assert.Equal("sale.tender", await RefusedAsync(Request([new(_tshirt, 1)], new Tender(_bkash, 600m, "TX1"))));
        Assert.Equal("sale.tender", await RefusedAsync(Request([new(_tshirt, 1)], new Tender(_bkash, 500m))));
        Assert.Equal("sale.tender", await RefusedAsync(Request([new(_tshirt, 1)], new Tender(_cash, 0m))));
        Assert.Empty(await _host.Db.Sales.ToListAsync(_ct));
    }

    [Fact]
    public async Task A_due_needs_a_registered_customer_within_their_credit_limit()
    {
        var regular = await CustomerAsync(2000m);
        var cashOnly = await CustomerAsync(0m);

        Assert.Equal("sale.due", await RefusedAsync(Request([new(_tshirt, 2)], new Tender(_cash, 400m))));
        Assert.Equal("sale.credit_limit", await RefusedAsync(Request([new(_tshirt, 2)], new Tender(_cash, 400m)) with { CustomerId = cashOnly }));

        var first = await SellAsync(Request([new(_tshirt, 2)], new Tender(_cash, 400m)) with { CustomerId = regular }); // owes ৳600
        var over = await Checkout.CheckoutAsync(Request([new(_tshirt, 3)], new Tender(_cash, 100m)) with { CustomerId = regular }, _ct); // +৳1,400 → ৳2,000 ok? no: 600 + 1,400 = 2,000
        Assert.True(over.IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.Equal("sale.credit_limit", await RefusedAsync(Request([new(_tshirt, 1)], new Tender(_cash, 499.99m)) with { CustomerId = regular }));

        Assert.Equal((1000m, 400m, 600m), (first.GrandTotal, first.Paid, first.Due));
        var sale = await _host.Db.Sales.AsNoTracking().SingleAsync(s => s.Id == first.SaleId, _ct);
        Assert.Equal((400m, 600m), (sale.PaidAmount, sale.DueAmount));
    }

    [Fact]
    public async Task A_credit_sale_with_no_money_down_is_allowed_within_the_limit()
    {
        var regular = await CustomerAsync(5000m);

        var result = await SellAsync(new CheckoutRequest(Guid.NewGuid(), [new(_tshirt, 1)], [], CustomerId: regular));

        Assert.Equal((500m, 0m, 500m), (result.GrandTotal, result.Paid, result.Due));
        Assert.Empty(await _host.Db.Payments.ToListAsync(_ct));
    }

    [Fact]
    public async Task Short_stock_keeps_nothing()
    {
        var result = await Checkout.CheckoutAsync(Request([new(_tshirt, 1), new(_polo, 3)], new Tender(_cash, 3000m)), _ct);

        Assert.Equal(CheckoutErrors.Insufficient, result.Errors[0].Code);
        Assert.Contains("POL-1-", result.Errors[0].Message, StringComparison.Ordinal);
        _host.Db.ChangeTracker.Clear();
        Assert.Empty(await _host.Db.Sales.ToListAsync(_ct));
        Assert.Empty(await _host.Db.Payments.ToListAsync(_ct));
        Assert.Equal((10, 2), (await OnHandAsync(_tshirt), await OnHandAsync(_polo)));
    }

    [Fact]
    public async Task Submitting_the_same_checkout_twice_sells_once()
    {
        var request = Request([new(_tshirt, 1)], new Tender(_cash, 500m));

        var first = await SellAsync(request);
        var second = await SellAsync(request);

        Assert.Equal((first.SaleId, first.InvoiceNumber, true), (second.SaleId, second.InvoiceNumber, second.WasRepeat));
        Assert.Equal(9, await OnHandAsync(_tshirt));
        Assert.Single(await _host.Db.Payments.ToListAsync(_ct));
    }

    [Fact]
    public async Task Prices_always_come_from_the_catalogue_at_the_moment_of_sale()
    {
        await _host.Db.ProductVariants.Where(v => v.Id == _tshirt).ExecuteUpdateAsync(s => s.SetProperty(v => v.SellingPrice, 450m), _ct);

        var result = await SellAsync(Request([new(_tshirt, 2)], new Tender(_cash, 900m)));

        Assert.Equal(900m, result.GrandTotal);
        Assert.Equal(450m, await _host.Db.SaleLines.Select(l => l.UnitPrice).SingleAsync(_ct));
    }

    [Fact]
    public async Task A_discount_above_the_limit_needs_a_managers_password()
    {
        var lines = new[] { new CartLine(_tshirt, 2, Discount.Percent(20m)) }; // ৳1,000 − 20% = ৳800

        Assert.Equal(CheckoutErrors.Override, await RefusedAsync(Request(lines, new Tender(_cash, 800m))));
        Assert.Equal(CheckoutErrors.Override, await RefusedAsync(Request(lines, new Tender(_cash, 800m)) with { Override = new("manager", "wrong-password") }));
        Assert.Equal(CheckoutErrors.Override, await RefusedAsync(Request(lines, new Tender(_cash, 800m)) with { Override = new("cashier", Password) }));

        var approved = await SellAsync(Request(lines, new Tender(_cash, 800m)) with { Override = new("manager", Password) });

        Assert.Equal(800m, approved.GrandTotal);
        var managerId = await _host.Db.Users.Where(u => u.UserName == "manager").Select(u => u.Id).SingleAsync(_ct);
        Assert.Equal(managerId, await _host.Db.Sales.Select(s => s.DiscountApprovedById).SingleAsync(_ct));
    }

    [Fact]
    public async Task A_discount_within_the_limit_needs_no_approval()
    {
        var result = await SellAsync(Request([new(_tshirt, 2)], new Tender(_cash, 900m)) with { InvoiceDiscount = Discount.Percent(10m) });

        Assert.Equal(900m, result.GrandTotal);
        Assert.Null(await _host.Db.Sales.Select(s => s.DiscountApprovedById).SingleAsync(_ct));
    }

    [Fact]
    public async Task Without_an_open_register_nothing_can_be_sold()
    {
        _host.User.EmployeeId = null;

        Assert.Equal(CheckoutErrors.NoRegister, await RefusedAsync(Request([new(_tshirt, 1)], new Tender(_cash, 500m))));
    }

    [Fact]
    public async Task Inactive_items_and_double_lines_are_refused()
    {
        Assert.Equal("sale.lines", await RefusedAsync(Request([new(_tshirt, 1), new(_tshirt, 1)], new Tender(_cash, 1000m))));
        await _host.Db.ProductVariants.Where(v => v.Id == _polo).ExecuteUpdateAsync(s => s.SetProperty(v => v.IsActive, false), _ct);
        Assert.Equal("sale.item", await RefusedAsync(Request([new(_polo, 1)], new Tender(_cash, 800m))));
    }

    [Fact]
    public async Task The_preview_prices_the_cart_with_stock_in_the_registers_warehouse()
    {
        var preview = await Checkout.PreviewAsync([new(_tshirt, 2), new(_polo, 1, Discount.Amount(50m))], Discount.Amount(100m), _ct);

        Assert.True(preview.IsSuccess);
        Assert.Equal(1650m, preview.Value.Sale.GrandTotal);
        Assert.Equal([10, 2], preview.Value.Lines.Select(l => l.Available));
        Assert.Equal("Tee", preview.Value.Lines[0].ProductName);
        Assert.False(preview.Value.CashierMayDiscount);
    }

    [Fact]
    public async Task After_checkout_every_cache_agrees_with_the_ledgers()
    {
        var regular = await CustomerAsync(10_000m);
        await SellAsync(Request([new(_tshirt, 2)], new Tender(_cash, 300m), new Tender(_bkash, 200m, "TX-77")) with { CustomerId = regular });

        Assert.Empty(await _host.Scope.ServiceProvider.GetRequiredService<PaymentService>().FindReceiptMismatchesAsync(_ct));
        Assert.Empty(await _host.Scope.ServiceProvider.GetRequiredService<StockService>().FindMismatchesAsync(_ct));
        _host.User.Permissions.Add(Permissions.Parties.CustomersManage);
        Assert.Equal("customer.has_history", (await _host.Scope.ServiceProvider.GetRequiredService<CustomerService>().DeleteAsync(regular, _ct)).Errors[0].Code);
    }
}
