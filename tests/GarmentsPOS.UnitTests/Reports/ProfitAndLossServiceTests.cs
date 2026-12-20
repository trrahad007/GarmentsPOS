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

/// <summary>Profit and loss (RPT-02): every line from records with known amounts.</summary>
public sealed class ProfitAndLossServiceTests : IAsyncLifetime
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

    private ProfitAndLossService Reports => _host.Scope.ServiceProvider.GetRequiredService<ProfitAndLossService>();

    private void ActAs(string role)
    {
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(role));
    }

    private Task<ProfitAndLossReport> ReportAsync(DateOnly from, DateOnly to) =>
        Reports.GetAsync(new ProfitAndLossQuery(DateRangePreset.Custom, from, to), _ct).ContinueWith(t => t.Result.Value, TaskScheduler.Default);

    /// <summary>A sale of <paramref name="quantity"/> at ৳575 each (৳75 of it VAT), cost ৳300 each.</summary>
    private async Task<Sale> SaleAsync(DateOnly date, int quantity, SaleStatus status = SaleStatus.Completed)
    {
        var sale = new Sale
        {
            InvoiceNumber = $"INV-T-{++_invoices}", SalespersonId = _employee, CashRegisterSessionId = _session, WarehouseId = _main,
            SaleAt = _host.Clock.UtcNow, BusinessDate = date, Subtotal = 575m * quantity, TaxTotal = 75m * quantity, GrandTotal = 575m * quantity,
            PaidAmount = 575m * quantity, Status = status, IdempotencyKey = Guid.NewGuid(),
        };
        sale.Lines.Add(new SaleLine
        {
            VariantId = _variant, Quantity = quantity, UnitPrice = 575m, TaxAmount = 75m * quantity, LineTotal = 575m * quantity, NetUnitPrice = 575m, UnitCost = 300m,
        });
        _host.Db.Sales.Add(sale);
        await _host.Db.SaveChangesAsync(_ct);
        return sale;
    }

    [Fact]
    public async Task The_statement_adds_up_sales_returns_costs_losses_and_expenses()
    {
        var sale = await SaleAsync(Dec10, 4);                       // ৳2,000 net, ৳300 VAT, cost ৳1,200
        await SaleAsync(Dec11, 2);                                   // ৳1,000 net, ৳150 VAT, cost ৳600
        await SaleAsync(Dec11, 3, SaleStatus.Cancelled);             // left out

        // One shirt from the first sale comes back on the 11th: refund ৳575 (৳75 of it VAT), cost ৳300.
        var salesReturn = new SalesReturn
        {
            ReturnNumber = "SR-T-1", SaleId = sale.Id, WarehouseId = _main, ReturnAt = _host.Clock.UtcNow, BusinessDate = Dec11, Reason = "Too small",
            Status = SalesReturnStatus.Completed, RefundTotal = 575m,
        };
        salesReturn.Lines.Add(new SalesReturnLine { SaleLineId = sale.Lines[0].Id, VariantId = _variant, Quantity = 1, RefundAmount = 575m, UnitCost = 300m });
        _host.Db.SalesReturns.Add(salesReturn);

        // Stock losses on the 11th: 2 lost (৳600) and 1 found (৳300 gain); 3 damaged held in rejections (not a loss yet).
        var loss = new StockAdjustment
        {
            AdjustmentNumber = "ADJ-T-1", WarehouseId = _main, Reason = StockAdjustmentReason.CountCorrection, Notes = "Count",
            Status = StockAdjustmentStatus.Approved, RequestedAt = _host.Clock.UtcNow, ApprovedAt = _host.Clock.UtcNow,
        };
        loss.Lines.Add(new StockAdjustmentLine { VariantId = _variant, QuantityChange = -1, UnitCost = 300m });
        var held = new StockAdjustment
        {
            AdjustmentNumber = "ADJ-T-2", WarehouseId = _main, Reason = StockAdjustmentReason.Damage, Notes = "Leak", RejectionReasonId = _reason,
            Status = StockAdjustmentStatus.Approved, RequestedAt = _host.Clock.UtcNow, ApprovedAt = _host.Clock.UtcNow,
        };
        held.Lines.Add(new StockAdjustmentLine { VariantId = _variant, QuantityChange = -3, UnitCost = 300m });
        var pending = new StockAdjustment
        {
            AdjustmentNumber = "ADJ-T-3", WarehouseId = _main, Reason = StockAdjustmentReason.LossOrTheft, Notes = "Not decided",
            Status = StockAdjustmentStatus.PendingApproval, RequestedAt = _host.Clock.UtcNow,
        };
        pending.Lines.Add(new StockAdjustmentLine { VariantId = _variant, QuantityChange = -5 });
        _host.Db.StockAdjustments.AddRange(loss, held, pending);
        await _host.Db.SaveChangesAsync(_ct);

        // Of the held goods, 2 are scrapped (৳600 loss); goods refused at receiving and scrapped cost the shop nothing.
        var heldRejection = new Rejection { VariantId = _variant, WarehouseId = _main, SourceType = RejectionSource.StockAdjustment, SourceId = held.Id, Quantity = 3, RejectionReasonId = _reason, RejectedAt = _host.Clock.UtcNow, QuantityResolved = 2 };
        heldRejection.Resolutions.Add(new RejectionResolution { Disposition = RejectionDisposition.Scrapped, Quantity = 2, UnitCost = 300m, Notes = "Ruined", ResolvedAt = _host.Clock.UtcNow });
        var refused = new Rejection { VariantId = _variant, WarehouseId = _main, SourceType = RejectionSource.GoodsReceipt, SourceId = 1, Quantity = 1, RejectionReasonId = _reason, RejectedAt = _host.Clock.UtcNow, QuantityResolved = 1 };
        refused.Resolutions.Add(new RejectionResolution { Disposition = RejectionDisposition.Scrapped, Quantity = 1, UnitCost = 300m, Notes = "Junk", ResolvedAt = _host.Clock.UtcNow });
        _host.Db.Rejections.AddRange(heldRejection, refused);

        // Expenses: rent on the 10th, tea on the 11th, and a voided one that doesn't count.
        var rent = await _host.Db.ExpenseCategories.Where(c => c.Name == "Rent").Select(c => c.Id).SingleAsync(_ct);
        var tea = await _host.Db.ExpenseCategories.Where(c => c.Name == "Tea and refreshments").Select(c => c.Id).SingleAsync(_ct);
        var cash = await _host.Db.PaymentMethods.Where(p => p.Code == "CASH").Select(p => p.Id).SingleAsync(_ct);
        Expense Spend(string number, int category, decimal amount, DateOnly date, ExpenseStatus status = ExpenseStatus.Posted) => new()
        {
            ExpenseNumber = number, ExpenseCategoryId = category, Amount = amount, ExpenseDate = date, Description = number, PaymentMethodId = cash,
            Status = status, RecordedAt = _host.Clock.UtcNow, VoidedAt = status == ExpenseStatus.Voided ? _host.Clock.UtcNow : null,
            VoidReason = status == ExpenseStatus.Voided ? "Mistake" : null,
        };
        _host.Db.Expenses.AddRange(Spend("EXP-T-1", rent, 500m, Dec10), Spend("EXP-T-2", tea, 80m, Dec11), Spend("EXP-T-3", rent, 999m, Dec11, ExpenseStatus.Voided));
        await _host.Db.SaveChangesAsync(_ct);

        var r = await ReportAsync(Dec10, Dec11);

        Assert.Equal((2, 3000m), (r.SalesCount, r.GrossSales));
        Assert.Equal((1, 500m), (r.ReturnsCount, r.Returns));
        Assert.Equal(2500m, r.NetRevenue);
        Assert.Equal((1800m, 300m, 1500m), (r.CostOfSales, r.CostOfReturns, r.CostOfGoodsSold));
        Assert.Equal((1000m, 40.0m), (r.GrossProfit, r.GrossMarginPercent));
        Assert.Equal((300m, 600m, 900m), (r.AdjustmentLosses, r.ScrappedLosses, r.StockLosses));
        Assert.Equal([("Rent", 500m), ("Tea and refreshments", 80m)], r.Expenses.Select(e => (e.Category, e.Amount)));
        Assert.Equal(-480m, r.NetProfit); // 1,000 − 900 − 580
        Assert.Equal(375m, r.VatCollected); // 450 − 75

        Assert.Equal([Dec10, Dec11], r.Days.Select(d => d.Date));
        Assert.Equal((2000m, 1200m, 0m, 500m), (r.Days[0].NetRevenue, r.Days[0].CostOfGoodsSold, r.Days[0].StockLosses, r.Days[0].Expenses));
        Assert.Equal((500m, 300m, 900m, 80m), (r.Days[1].NetRevenue, r.Days[1].CostOfGoodsSold, r.Days[1].StockLosses, r.Days[1].Expenses));
        Assert.Equal(r.NetProfit, r.Days.Sum(d => d.NetProfit));

        var tenth = await ReportAsync(Dec10, Dec10);
        Assert.Equal((2000m, 0m, 300m), (tenth.NetRevenue, tenth.Returns, tenth.GrossProfit - 500m));
    }

    [Fact]
    public async Task A_return_approved_later_counts_on_the_approval_day()
    {
        var sale = await SaleAsync(Dec10, 2);
        var late = new SalesReturn
        {
            ReturnNumber = "SR-T-2", SaleId = sale.Id, WarehouseId = _main, ReturnAt = _host.Clock.UtcNow.AddDays(-1), BusinessDate = Dec10, Reason = "Faulty",
            Status = SalesReturnStatus.Completed, RefundTotal = 575m, ApprovedAt = _host.Clock.UtcNow, // approved on the 11th
        };
        late.Lines.Add(new SalesReturnLine { SaleLineId = sale.Lines[0].Id, VariantId = _variant, Quantity = 1, RefundAmount = 575m, UnitCost = 300m });
        _host.Db.SalesReturns.Add(late);
        await _host.Db.SaveChangesAsync(_ct);

        Assert.Equal(0m, (await ReportAsync(Dec10, Dec10)).Returns);
        Assert.Equal((500m, 300m), ((await ReportAsync(Dec11, Dec11)).Returns, (await ReportAsync(Dec11, Dec11)).CostOfReturns));
    }

    [Fact]
    public async Task Only_profit_report_holders_see_it_and_custom_ranges_are_checked()
    {
        Assert.False((await ReportAsync(Dec10, Dec11)).HasActivity);
        Assert.Equal(ProfitAndLossErrors.Range, (await Reports.GetAsync(new ProfitAndLossQuery(DateRangePreset.Custom, Dec11, Dec10), _ct)).Errors[0].Code);
        Assert.Equal(ProfitAndLossErrors.Range, (await Reports.GetAsync(new ProfitAndLossQuery(DateRangePreset.Custom, Dec10), _ct)).Errors[0].Code);
        Assert.Equal(ProfitAndLossErrors.Range, (await Reports.GetAsync(new ProfitAndLossQuery(DateRangePreset.Custom, Dec10.AddDays(-400), Dec10), _ct)).Errors[0].Code);
        var today = await Reports.GetAsync(new ProfitAndLossQuery(DateRangePreset.Today), _ct);
        Assert.Equal((Dec11, Dec11), (today.Value.Range.From, today.Value.Range.To));

        foreach (var role in new[] { Roles.SalesEmployee, Roles.InventoryOfficer })
        {
            ActAs(role);
            Assert.Equal(ProfitAndLossErrors.Forbidden, (await Reports.GetAsync(new ProfitAndLossQuery(), _ct)).Errors[0].Code);
        }
    }
}
