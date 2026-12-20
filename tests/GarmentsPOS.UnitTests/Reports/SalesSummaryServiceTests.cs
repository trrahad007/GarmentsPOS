using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Sales;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Reports;

/// <summary>Sales summary for dashboards and reports (DSH-02): figures, days, best sellers, payment mix, who sees what.</summary>
public sealed class SalesSummaryServiceTests : IAsyncLifetime
{
    private static readonly DateOnly Dec10 = new(2026, 12, 10);
    private static readonly DateOnly Dec11 = new(2026, 12, 11);
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _variant;
    private int _main;
    private int _employee;
    private int _session;
    private int _reason;
    private int _invoices;

    public async ValueTask InitializeAsync()
    {
        await _host.RoleSeeder.SeedAsync();
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit]);
        var category = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        var m = await _host.Db.Sizes.Where(s => s.Name == "M").Select(s => s.Id).ToListAsync(_ct);
        var navy = await _host.Db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).ToListAsync(_ct);
        var tee = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Tee", StyleCode = "TEE-1", CategoryId = category, DefaultSellingPrice = 500m }, _ct)).Value;
        await _host.Products.GenerateVariantsAsync(tee, new GenerateVariantsInput { SizeIds = m, ColorIds = navy }, _ct);
        _variant = await _host.Db.ProductVariants.Where(v => v.ProductId == tee).Select(v => v.Id).SingleAsync(_ct);
        _main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        _reason = await _host.Db.RejectionReasons.Select(r => r.Id).FirstAsync(_ct);
        var employee = new Employee { EmployeeCode = "EMP-1", FullName = "Cashier", Designation = "Sales" };
        _host.Db.Employees.Add(employee);
        await _host.Db.SaveChangesAsync(_ct);
        _employee = employee.Id;
        var register = await _host.Db.CashRegisters.Select(r => r.Id).FirstAsync(_ct);
        var session = new CashRegisterSession { CashRegisterId = register, OpenedByEmployeeId = _employee, OpenedAt = _host.Clock.UtcNow, BusinessDate = Dec10 };
        _host.Db.CashRegisterSessions.Add(session);
        await _host.Db.SaveChangesAsync(_ct);
        _session = session.Id;
        ActAs(Roles.Manager);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private SalesSummaryService Summaries => _host.Scope.ServiceProvider.GetRequiredService<SalesSummaryService>();

    private void ActAs(string role)
    {
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(role));
    }

    private async Task<SalesSummary> SummaryAsync(DateOnly from, DateOnly to) =>
        (await Summaries.GetAsync(new SalesSummaryQuery(DateRangePreset.Custom, from, to), _ct)).Value;

    /// <summary>A sale of <paramref name="quantity"/> at ৳575 each (৳75 of it VAT), cost ৳300 each.</summary>
    private async Task<Sale> SaleAsync(DateOnly date, int quantity, SaleStatus status = SaleStatus.Completed, int? salesperson = null, string method = "CASH")
    {
        var sale = new Sale
        {
            InvoiceNumber = $"INV-T-{++_invoices}", SalespersonId = salesperson ?? _employee, CashRegisterSessionId = _session, WarehouseId = _main,
            SaleAt = _host.Clock.UtcNow, BusinessDate = date, Subtotal = 575m * quantity, TaxTotal = 75m * quantity, GrandTotal = 575m * quantity,
            PaidAmount = 575m * quantity, Status = status, IdempotencyKey = Guid.NewGuid(),
        };
        sale.Lines.Add(new SaleLine
        {
            VariantId = _variant, Quantity = quantity, UnitPrice = 575m, TaxAmount = 75m * quantity, LineTotal = 575m * quantity, NetUnitPrice = 575m, UnitCost = 300m,
        });
        _host.Db.Sales.Add(sale);
        await _host.Db.SaveChangesAsync(_ct);
        var methodId = await _host.Db.PaymentMethods.Where(p => p.Code == method).Select(p => p.Id).SingleAsync(_ct);
        var payment = new Payment
        {
            PaymentNumber = $"PAY-T-{_invoices}", Direction = PaymentDirection.Inbound, PaymentMethodId = methodId, Amount = sale.GrandTotal,
            PaidAt = _host.Clock.UtcNow, Status = PaymentStatus.Posted, TransactionReference = method == "CASH" ? null : $"REF-{_invoices}",
        };
        payment.Allocations.Add(new PaymentAllocation { SaleId = sale.Id, Amount = sale.GrandTotal });
        _host.Db.Payments.Add(payment);
        await _host.Db.SaveChangesAsync(_ct);
        return sale;
    }

    [Fact]
    public async Task Figures_days_best_sellers_and_payments_follow_the_sales()
    {
        var sale = await SaleAsync(Dec10, 4);                         // ৳2,000 net, cost ৳1,200, cash
        await SaleAsync(Dec11, 2, method: "BKASH");                   // ৳1,000 net, cost ৳600, bKash
        await SaleAsync(Dec11, 3, SaleStatus.Cancelled);              // left out
        var salesReturn = new SalesReturn
        {
            ReturnNumber = "SR-T-1", SaleId = sale.Id, WarehouseId = _main, ReturnAt = _host.Clock.UtcNow, BusinessDate = Dec11, Reason = "Too small",
            Status = SalesReturnStatus.Completed, RefundTotal = 575m,
        };
        salesReturn.Lines.Add(new SalesReturnLine { SaleLineId = sale.Lines[0].Id, VariantId = _variant, Quantity = 1, RefundAmount = 575m, UnitCost = 300m });
        _host.Db.SalesReturns.Add(salesReturn);
        await _host.Db.SaveChangesAsync(_ct);

        var s = await SummaryAsync(Dec10.AddDays(-1), Dec11);

        Assert.Equal((2, 5, 3000m, 1, 500m), (s.SalesCount, s.UnitsSold, s.GrossSales, s.ReturnsCount, s.Returns));
        Assert.Equal((2500m, 1500m, 1000m, 40.0m, 1500m), (s.NetRevenue, s.CostOfGoodsSold, s.GrossProfit, s.GrossMarginPercent, s.AverageSale));
        Assert.Equal([Dec10.AddDays(-1), Dec10, Dec11], s.Days.Select(d => d.Date)); // every day, even empty ones
        Assert.Equal([(0, 0m, 0m), (1, 2000m, 800m), (1, 500m, 200m)], s.Days.Select(d => (d.Sales, d.NetRevenue, d.GrossProfit)));
        var top = Assert.Single(s.TopProducts);
        Assert.Equal(("Tee", 5, 2500m), (top.ProductName, top.Units, top.NetRevenue));
        Assert.Equal([("Cash", 2300m), ("bKash", 1150m)], s.Payments.Select(p => (p.Method, p.Amount)));
    }

    [Fact]
    public async Task Sales_staff_with_own_figures_see_only_their_sales_and_others_none()
    {
        var other = new Employee { EmployeeCode = "EMP-2", FullName = "Other", Designation = "Sales" };
        _host.Db.Employees.Add(other);
        await _host.Db.SaveChangesAsync(_ct);
        await SaleAsync(Dec11, 1);
        await SaleAsync(Dec11, 2, salesperson: other.Id);

        Assert.Equal(2, (await SummaryAsync(Dec11, Dec11)).SalesCount);
        _host.User.Permissions.Clear();
        _host.User.Permissions.Add(Permissions.Reports.SalesOwn);
        _host.User.EmployeeId = other.Id;
        var own = await SummaryAsync(Dec11, Dec11);
        Assert.Equal((1, 1000m), (own.SalesCount, own.GrossSales));

        ActAs(Roles.InventoryOfficer);
        Assert.Equal("report.forbidden", (await Summaries.GetAsync(new SalesSummaryQuery(), _ct)).Errors[0].Code);
        Assert.Equal("report.forbidden", (await Summaries.GetManagerOverviewAsync(new SalesSummaryQuery(), _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task The_manager_overview_adds_dues_payables_approvals_and_open_registers()
    {
        var due = await SaleAsync(Dec11, 1);
        var tracked = await _host.Db.Sales.SingleAsync(x => x.Id == due.Id, _ct);
        (tracked.PaidAmount, tracked.DueAmount) = (0m, 575m);
        await _host.Db.SaveChangesAsync(_ct);

        var o = (await Summaries.GetManagerOverviewAsync(new SalesSummaryQuery(DateRangePreset.Today), _ct)).Value;

        Assert.Equal((575m, 1, 0m, 1, 0), (o.CustomerDues, o.CustomersOwing, o.SupplierPayables, o.OpenRegisters, o.Approvals.Total));
        Assert.Equal("report.range", (await Summaries.GetManagerOverviewAsync(new SalesSummaryQuery(DateRangePreset.Custom, Dec11, Dec10), _ct)).Errors[0].Code);
    }
}
