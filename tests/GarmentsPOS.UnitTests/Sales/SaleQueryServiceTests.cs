using GarmentsPOS.Application.Common.Validation;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Sales;

/// <summary>Invoice history (POS-05): who sees which sales, what an invoice shows, and searching.</summary>
public sealed class SaleQueryServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _tshirt;   // ৳500
    private int _polo;     // ৳800
    private int _cash;
    private int _bkash;
    private (int Employee, string User) _farzana;
    private (int Employee, string User) _sabbir;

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
        Assert.True((await opening.PostAsync(new OpeningStockInput(main, [new(_tshirt, 20, 300m), new(_polo, 20, 450m)]), _ct)).IsSuccess);
        _cash = await _host.Db.PaymentMethods.Where(x => x.Code == "CASH").Select(x => x.Id).SingleAsync(_ct);
        _bkash = await _host.Db.PaymentMethods.Where(x => x.Code == "BKASH").Select(x => x.Id).SingleAsync(_ct);

        _farzana = await StaffAsync("farzana", "Farzana Akter");
        _sabbir = await StaffAsync("sabbir", "Sabbir Hasan");
        var registers = await _host.Db.CashRegisters.OrderBy(r => r.Name).Select(r => r.Id).ToListAsync(_ct);
        var shifts = _host.Scope.ServiceProvider.GetRequiredService<CashRegisterService>();
        ActAs(_farzana, Roles.SalesEmployee);
        Assert.True((await shifts.OpenAsync(registers[0], 1000m, null, _ct)).IsSuccess);
        ActAs(_sabbir, Roles.SalesEmployee);
        Assert.True((await shifts.OpenAsync(registers[1], 1000m, null, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private SaleQueryService Sales => _host.Scope.ServiceProvider.GetRequiredService<SaleQueryService>();

    private async Task<(int, string)> StaffAsync(string userName, string name)
    {
        var employee = new Employee { EmployeeCode = "EMP-" + userName, FullName = name, Designation = "Sales" };
        _host.Db.Employees.Add(employee);
        await _host.Db.SaveChangesAsync(_ct);
        var user = new ApplicationUser { UserName = userName, Email = userName + "@shop.test", FullName = name, IsActive = true, EmployeeId = employee.Id };
        Assert.True((await _host.Users.CreateAsync(user, "Garments2026")).Succeeded);
        Assert.True((await _host.Users.AddToRoleAsync(user, Roles.SalesEmployee)).Succeeded);
        return (employee.Id, user.Id);
    }

    private void ActAs((int Employee, string User)? staff, params string[] roles)
    {
        _host.User.UserId = staff?.User ?? "someone-else";
        _host.User.EmployeeId = staff?.Employee;
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(roles));
    }

    private async Task<int> CustomerAsync(string name, string phone)
    {
        var customer = new Customer { CustomerCode = "CUS-" + Guid.NewGuid().ToString("N")[..6], FullName = name, Phone = phone, PhoneKey = ContactFormat.PhoneKey(phone), CreditLimit = 5000m };
        _host.Db.Customers.Add(customer);
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.ChangeTracker.Clear();
        return customer.Id;
    }

    private async Task<CheckoutResult> SellAsync(CheckoutRequest request)
    {
        var result = await _host.Scope.ServiceProvider.GetRequiredService<CheckoutService>().CheckoutAsync(request, _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        _host.Db.ChangeTracker.Clear();
        return result.Value;
    }

    private Task<CheckoutResult> SellAsync(IReadOnlyList<CartLine> lines, params Tender[] tenders) =>
        SellAsync(new CheckoutRequest(Guid.NewGuid(), lines, tenders));

    [Fact]
    public async Task Salespeople_see_only_their_own_sales_and_managers_see_all()
    {
        ActAs(_farzana, Roles.SalesEmployee);
        var hers = await SellAsync([new(_tshirt, 1)], new Tender(_cash, 500m));
        ActAs(_sabbir, Roles.SalesEmployee);
        var his = await SellAsync([new(_polo, 1)], new Tender(_cash, 800m));

        var sabbirSees = await Sales.ListAsync(new SaleQuery(), _ct);
        Assert.Equal([his.SaleId], sabbirSees.Items.Select(r => r.Id));
        Assert.False(Sales.SeesAllSales);
        Assert.NotNull(await Sales.GetAsync(his.SaleId, _ct));
        Assert.Null(await Sales.GetAsync(hers.SaleId, _ct)); // someone else's invoice behaves as missing

        ActAs(null, Roles.Manager);
        Assert.Equal([his.SaleId, hers.SaleId], (await Sales.ListAsync(new SaleQuery(), _ct)).Items.Select(r => r.Id));
        Assert.True(Sales.SeesAllSales);
        Assert.Equal("Farzana Akter", (await Sales.GetAsync(hers.SaleId, _ct))?.Salesperson);

        ActAs(null, Roles.Admin); // sales.view.all without selling
        Assert.Equal(2, (await Sales.ListAsync(new SaleQuery(), _ct)).TotalCount);

        ActAs(null, Roles.InventoryOfficer);
        Assert.Equal(0, (await Sales.ListAsync(new SaleQuery(), _ct)).TotalCount);
        Assert.Null(await Sales.GetAsync(his.SaleId, _ct));
    }

    [Fact]
    public async Task A_salesperson_login_without_an_employee_sees_nothing()
    {
        ActAs(_farzana, Roles.SalesEmployee);
        var sale = await SellAsync([new(_tshirt, 1)], new Tender(_cash, 500m));

        _host.User.EmployeeId = null;
        Assert.Equal(0, (await Sales.ListAsync(new SaleQuery(), _ct)).TotalCount);
        Assert.Null(await Sales.GetAsync(sale.SaleId, _ct));
    }

    [Fact]
    public async Task An_invoice_shows_items_payments_change_and_the_customer()
    {
        var customer = await CustomerAsync("Ayesha Siddiqua", "01712-345678");
        ActAs(_farzana, Roles.SalesEmployee);
        // 2 × ৳500 (৳100 off the tees) + ৳800 = ৳1,700; bKash ৳700, cash ৳1,500 handed over → ৳500 change.
        var result = await SellAsync(new CheckoutRequest(Guid.NewGuid(),
            [new(_tshirt, 2, new Discount(DiscountKind.Amount, 100m)), new(_polo, 1)],
            [new Tender(_bkash, 700m, "TRX123"), new Tender(_cash, 1500m)], CustomerId: customer));

        var sale = await Sales.GetAsync(result.SaleId, _ct);

        Assert.NotNull(sale);
        Assert.Equal((result.InvoiceNumber, 1700m, 1700m, 0m, 500m, 3), (sale.InvoiceNumber, sale.GrandTotal, sale.PaidAmount, sale.DueAmount, sale.ChangeGiven, sale.Quantity));
        Assert.Equal(("Ayesha Siddiqua", "01712-345678"), (sale.Customer?.Name, sale.Customer?.Phone));
        Assert.Equal((1800m, 100m), (sale.Subtotal, sale.DiscountTotal));
        Assert.Equal([("Tee", "Navy", "M", 2, 500m, 100m, 900m), ("Polo", "Navy", "M", 1, 800m, 0m, 800m)],
            sale.Lines.Select(l => (l.ProductName, l.ColorName, l.SizeName, l.Quantity, l.UnitPrice, l.LineDiscount, l.LineTotal)));
        Assert.Equal([("bKash", 700m, "TRX123", false), ("Cash", 1000m, (string?)null, true)],
            sale.Payments.OrderBy(p => p.IsCash).Select(p => (p.Method, p.Amount, p.Reference, p.IsCash)));
        Assert.Equal(1500m, sale.CashTendered); // ৳1,000 kept + ৳500 handed back
    }

    [Fact]
    public async Task A_repeated_checkout_still_reports_the_change_given()
    {
        ActAs(_farzana, Roles.SalesEmployee);
        var request = new CheckoutRequest(Guid.NewGuid(), [new(_tshirt, 1)], [new Tender(_cash, 1000m)]);

        var first = await SellAsync(request);
        var repeat = await SellAsync(request);

        Assert.Equal((500m, 500m, true), (first.Change, repeat.Change, repeat.WasRepeat));
    }

    [Fact]
    public async Task Search_finds_invoices_by_number_customer_name_or_mobile_number()
    {
        var ayesha = await CustomerAsync("Ayesha Siddiqua", "01712-345678");
        var karim = await CustomerAsync("Karim Ahmed", "01811-202026");
        ActAs(_farzana, Roles.SalesEmployee);
        var first = await SellAsync(new CheckoutRequest(Guid.NewGuid(), [new(_tshirt, 1)], [new Tender(_cash, 500m)], CustomerId: ayesha));
        var second = await SellAsync(new CheckoutRequest(Guid.NewGuid(), [new(_polo, 1)], [new Tender(_cash, 800m)], CustomerId: karim));
        var walkIn = await SellAsync([new(_tshirt, 1)], new Tender(_cash, 500m));

        async Task<IEnumerable<int>> Find(string text) => (await Sales.ListAsync(new SaleQuery(text), _ct)).Items.Select(r => r.Id);

        Assert.Equal([first.SaleId], await Find(first.InvoiceNumber));
        Assert.Equal([first.SaleId], await Find("Ayesha")); // SQL Server compares without case; SQLite tests use the stored case
        Assert.Equal([second.SaleId], await Find("+880 1811 202026")); // same number, written another way
        Assert.Equal([walkIn.SaleId, second.SaleId, first.SaleId], await Find("INV-")); // letters: not read as a phone number
        Assert.Empty(await Find("nobody"));
    }

    [Fact]
    public async Task Filters_by_business_date_and_status()
    {
        ActAs(_farzana, Roles.SalesEmployee);
        var sale = await SellAsync([new(_tshirt, 1)], new Tender(_cash, 500m));
        var today = await _host.Db.Sales.Where(s => s.Id == sale.SaleId).Select(s => s.BusinessDate).SingleAsync(_ct);

        Assert.Equal(1, (await Sales.ListAsync(new SaleQuery(From: today, To: today), _ct)).TotalCount);
        Assert.Equal(0, (await Sales.ListAsync(new SaleQuery(From: today.AddDays(1)), _ct)).TotalCount);
        Assert.Equal(1, (await Sales.ListAsync(new SaleQuery(Status: SaleStatus.Completed), _ct)).TotalCount);
        Assert.Equal(0, (await Sales.ListAsync(new SaleQuery(Status: SaleStatus.Cancelled), _ct)).TotalCount);
    }

    [Fact]
    public async Task Invoices_keep_their_names_after_the_salesperson_or_item_is_removed()
    {
        ActAs(_farzana, Roles.SalesEmployee);
        var sale = await SellAsync([new(_tshirt, 1)], new Tender(_cash, 500m));
        var employee = await _host.Db.Employees.SingleAsync(e => e.Id == _farzana.Employee, _ct);
        _host.Db.Employees.Remove(employee); // soft delete
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.ChangeTracker.Clear();

        ActAs(null, Roles.Manager);
        var row = Assert.Single((await Sales.ListAsync(new SaleQuery(), _ct)).Items);
        Assert.Equal("Farzana Akter", row.Salesperson);
        Assert.Equal("Farzana Akter", (await Sales.GetAsync(sale.SaleId, _ct))?.Salesperson);
    }
}
