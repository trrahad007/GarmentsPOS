using GarmentsPOS.Application.Common.Validation;
using GarmentsPOS.Application.Features.Administration;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Features.Purchasing;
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

namespace GarmentsPOS.UnitTests.Reconciliation;

/// <summary>
/// QA-03: one shop day through every flow that moves stock or money, by the people who would do it, with the real
/// services. Afterwards the ledger and the money caches must reconcile (health check), and the balances must equal
/// the figures worked out by hand from the business rules:
/// <code>
/// Tee   20 opening − 2 sold + 1 returned − 1 sold + 1 cancelled − 1 damaged                          = 18
/// Polo  20 opening + 8 accepted (2 refused) − 3 sold − 1 returned to supplier; 3 moved to BACK        = 21 MAIN + 3 BACK
/// Customer due   2,400 − 400 paid at the till − 1,500 collected                                       = ৳500
/// Supplier owed  8 × 460 = 3,680 − 460 returned − 2,000 paid (a 1,000 payment voided)                 = ৳1,220
/// Drawer   2,000 float + 1,000 + 400 + 1,500 − 500 refund + 500 sale − 500 cancellation refund        = ৳4,400
/// </code>
/// </summary>
public sealed class LedgerReconciliationTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _tee;
    private int _polo;
    private int _main;
    private int _back;
    private int _cash;
    private int _bkash;
    private int _bank;
    private int _customer;
    private int _supplier;
    private int _session;
    private (int Employee, string User) _cashier;
    private (int Employee, string User) _manager;
    private (int Employee, string User) _manager2;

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
        _tee = await _host.Db.ProductVariants.Where(v => v.ProductId == tee).Select(v => v.Id).SingleAsync(_ct);
        _polo = await _host.Db.ProductVariants.Where(v => v.ProductId == polo).Select(v => v.Id).SingleAsync(_ct);
        _main = await _host.Db.Warehouses.Where(w => w.Code == "MAIN").Select(w => w.Id).SingleAsync(_ct);
        _back = await _host.Db.Warehouses.Where(w => w.Code == "BACK").Select(w => w.Id).SingleAsync(_ct);
        Assert.True((await Get<OpeningStockService>().PostAsync(new OpeningStockInput(_main, [new(_tee, 20, 300m), new(_polo, 20, 450m)]), _ct)).IsSuccess);
        _cash = await MethodAsync("CASH");
        _bkash = await MethodAsync("BKASH");
        _bank = await MethodAsync("BANK");
        var customer = new Customer { CustomerCode = "CUS-0001", FullName = "Ayesha Siddiqua", Phone = "01712345678", PhoneKey = ContactFormat.PhoneKey("01712345678"), CreditLimit = 5000m };
        _host.Db.Customers.Add(customer);
        await _host.Db.SaveChangesAsync(_ct);
        _customer = customer.Id;
        _host.User.Permissions.Add(Permissions.Parties.SuppliersManage);
        _supplier = (await _host.Suppliers.SaveAsync(null, new SupplierInput { Name = "Dhaka Fabrics", PaymentTermsDays = 30 }, _ct)).Value;

        _cashier = await StaffAsync("cashier", Roles.SalesEmployee);
        _manager = await StaffAsync("manager", Roles.Manager);
        _manager2 = await StaffAsync("manager2", Roles.Manager);
        ActAs(_cashier, Roles.SalesEmployee);
        var register = await _host.Db.CashRegisters.OrderBy(r => r.Name).Select(r => r.Id).FirstAsync(_ct);
        Assert.True((await Get<CashRegisterService>().OpenAsync(register, 2000m, null, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        _session = await _host.Db.CashRegisterSessions.Select(s => s.Id).SingleAsync(_ct);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private T Get<T>() where T : notnull => _host.Scope.ServiceProvider.GetRequiredService<T>();

    private Task<int> MethodAsync(string code) => _host.Db.PaymentMethods.Where(x => x.Code == code).Select(x => x.Id).SingleAsync(_ct);

    private async Task<(int, string)> StaffAsync(string userName, string role)
    {
        var employee = new Employee { EmployeeCode = "EMP-" + userName, FullName = userName, Designation = role };
        _host.Db.Employees.Add(employee);
        await _host.Db.SaveChangesAsync(_ct);
        var user = new ApplicationUser { UserName = userName, Email = userName + "@shop.test", FullName = userName, IsActive = true, EmployeeId = employee.Id };
        Assert.True((await _host.Users.CreateAsync(user, "Garments2026")).Succeeded);
        Assert.True((await _host.Users.AddToRoleAsync(user, role)).Succeeded);
        return (employee.Id, user.Id);
    }

    private void ActAs((int Employee, string User) staff, string role)
    {
        _host.Db.ChangeTracker.Clear();
        _host.User.UserId = staff.User;
        _host.User.EmployeeId = staff.Employee;
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(role));
    }

    private static void Ok(Application.Common.Results.Result result, string step) =>
        Assert.True(result.IsSuccess, $"{step}: {(result.IsFailure ? result.Errors[0].Message : "")}");

    private static T Ok<T>(Application.Common.Results.Result<T> result, string step)
    {
        Assert.True(result.IsSuccess, $"{step}: {(result.IsFailure ? result.Errors[0].Message : "")}");
        return result.Value;
    }

    private async Task<int> SellAsync(IReadOnlyList<CartLine> lines, int? customerId, params Tender[] tenders)
    {
        ActAs(_cashier, Roles.SalesEmployee);
        return Ok(await Get<CheckoutService>().CheckoutAsync(new CheckoutRequest(Guid.NewGuid(), lines, tenders, CustomerId: customerId), _ct), "sale").SaleId;
    }

    private Task<int> OnHandAsync(int variant, int warehouse) =>
        _host.Db.StockBalances.AsNoTracking().Where(b => b.VariantId == variant && b.WarehouseId == warehouse).Select(b => b.QuantityOnHand).SingleOrDefaultAsync(_ct);

    [Fact]
    public async Task A_shop_day_through_every_stock_and_money_flow_reconciles_to_the_hand_worked_figures()
    {
        // Purchasing: 10 polos ordered at ৳460; 8 accepted, 2 refused.
        ActAs(_manager, Roles.Manager);
        var orders = Get<PurchaseOrderService>();
        var order = Ok(await orders.SaveDraftAsync(null, new PurchaseOrderInput { SupplierId = _supplier, WarehouseId = _main, Lines = [new(_polo, 10, 460m)] }, _ct), "PO draft");
        _host.Db.ChangeTracker.Clear();
        Ok(await orders.SubmitAsync(order, await PoVersionAsync(order), _ct), "PO submit");
        _host.Db.ChangeTracker.Clear();
        Ok(await orders.ApproveAsync(order, await PoVersionAsync(order), null, _ct), "PO approve");
        _host.Db.ChangeTracker.Clear();
        var poLine = await _host.Db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == order).Select(l => l.Id).SingleAsync(_ct);
        var damaged = await _host.Db.RejectionReasons.Where(r => r.Name == "Damaged").Select(r => r.Id).SingleAsync(_ct);
        var receipt = Ok(await Get<GoodsReceiptService>().PostAsync(order, new GoodsReceiptInput
        {
            Version = await PoVersionAsync(order), SupplierInvoiceNumber = "DF-1001", Lines = [new GoodsReceiptLineInput(poLine, 8, 2, damaged, "Torn")],
        }, _ct), "goods receipt");

        // Sales: cash sale, sale on credit, collection, return, sale then cancellation.
        var cashSale = await SellAsync([new(_tee, 2)], null, new Tender(_cash, 1000m));
        await SellAsync([new(_polo, 3)], _customer, new Tender(_cash, 400m));
        ActAs(_cashier, Roles.SalesEmployee);
        Ok(await Get<CustomerAccountService>().CollectAsync(_customer, new DueCollectionRequest(_cash, 1500m), _ct), "collect due");
        ActAs(_cashier, Roles.SalesEmployee);
        var teeLine = await _host.Db.SaleLines.Where(l => l.SaleId == cashSale).Select(l => l.Id).SingleAsync(_ct);
        Ok(await Get<SalesReturnService>().CreateAsync(new SalesReturnRequest(cashSale, [new(teeLine, 1, ReturnCondition.Resellable)], "Wrong size", _cash), _ct), "sales return");
        var cancelled = await SellAsync([new(_tee, 1)], null, new Tender(_cash, 500m));
        ActAs(_manager, Roles.Manager);
        var saleVersion = await _host.Db.Sales.Where(s => s.Id == cancelled).Select(s => s.Version).SingleAsync(_ct);
        Ok(await Get<SaleCancellationService>().CancelAsync(cancelled, saleVersion, "Customer changed mind", _ct), "cancel sale");

        // Supplier money: a bKash payment voided, then a bank payment; one polo returned to the supplier.
        ActAs(_manager, Roles.Manager);
        var voided = Ok(await Get<SupplierAccountService>().PayAsync(_supplier, new SupplierPaymentRequest(_bkash, 1000m, "BK-1"), _ct), "supplier payment 1");
        ActAs(_manager, Roles.Manager);
        var paymentVersion = await _host.Db.Payments.Where(p => p.Id == voided.PaymentId).Select(p => p.Version).SingleAsync(_ct);
        Ok(await Get<PaymentService>().VoidAsync(voided.PaymentId, paymentVersion, "Sent to the wrong number", _ct), "void payment");
        ActAs(_manager, Roles.Manager);
        Ok(await Get<SupplierAccountService>().PayAsync(_supplier, new SupplierPaymentRequest(_bank, 2000m, "BANK-77"), _ct), "supplier payment 2");
        ActAs(_manager, Roles.Manager);
        var grnLine = await _host.Db.GoodsReceiptLines.Where(l => l.GoodsReceiptId == receipt).Select(l => l.Id).SingleAsync(_ct);
        var purchaseReturn = Ok(await Get<PurchaseReturnService>().CreateAsync(new PurchaseReturnRequest(receipt, [new(grnLine, 1)], "Faded colour"), _ct), "purchase return");
        ActAs(_manager2, Roles.Manager);
        var returnVersion = await _host.Db.PurchaseReturns.Where(r => r.Id == purchaseReturn).Select(r => r.Version).SingleAsync(_ct);
        Ok(await Get<PurchaseReturnService>().ApproveAsync(purchaseReturn, returnVersion, _ct), "approve purchase return");

        // Stock: one damaged tee written off (requested and approved by different managers), three polos moved to BACK.
        ActAs(_manager, Roles.Manager);
        var adjustment = Ok(await Get<StockAdjustmentService>().CreateAsync(new StockAdjustmentRequest(_main, StockAdjustmentReason.Damage, "Stained", [new("TEE-1-NVY-M", -1)]), _ct), "adjustment");
        ActAs(_manager2, Roles.Manager);
        var adjustmentVersion = await _host.Db.StockAdjustments.Where(a => a.Id == adjustment).Select(a => a.Version).SingleAsync(_ct);
        Ok(await Get<StockAdjustmentService>().ApproveAsync(adjustment, adjustmentVersion, _ct), "approve adjustment");
        ActAs(_manager, Roles.Manager);
        Ok(await Get<StockTransferService>().CreateAsync(new StockTransferRequest(_main, _back, [new("POL-1-NVY-M", 3)]), _ct), "transfer");

        // 1. Every balance equals its ledger rows and every paid-amount cache equals its posted payments.
        _host.Db.ChangeTracker.Clear();
        _host.User.Permissions.Add(Permissions.Administration.SystemHealth);
        var health = (await Get<HealthCheckService>().RunAsync(_ct))!;
        Assert.True(health.IsHealthy, string.Join("; ", health.Stock.Select(s => $"{s.Sku}@{s.Warehouse} {s.OnHand}≠{s.LedgerTotal}").Concat(health.Payments.Select(p => $"{p.Document} {p.Cached}≠{p.FromPayments}"))));

        // 2. The hand-worked figures.
        Assert.Equal(18, await OnHandAsync(_tee, _main));
        Assert.Equal((21, 3), (await OnHandAsync(_polo, _main), await OnHandAsync(_polo, _back)));
        Assert.Equal(2, await _host.Db.Rejections.Where(r => r.VariantId == _polo).SumAsync(r => r.Quantity, _ct)); // refused goods never entered stock

        var customerDue = (await _host.Db.Sales.AsNoTracking().Where(s => s.CustomerId == _customer && s.Status == SaleStatus.Completed).Select(s => s.DueAmount).ToListAsync(_ct)).Sum();
        Assert.Equal(500m, customerDue);

        var receiptRow = await _host.Db.GoodsReceipts.AsNoTracking().SingleAsync(g => g.Id == receipt, _ct);
        Assert.Equal((3680m, 460m, 2000m), (receiptRow.AcceptedTotal, receiptRow.ReturnedAmount, receiptRow.PaidAmount));
        Assert.Equal(1220m, receiptRow.AcceptedTotal - receiptRow.ReturnedAmount - receiptRow.PaidAmount);
        Assert.Equal(PaymentStatus.Voided, await _host.Db.Payments.Where(p => p.Id == voided.PaymentId).Select(p => p.Status).SingleAsync(_ct));

        ActAs(_cashier, Roles.SalesEmployee);
        Assert.Equal(4400m, await Get<CashRegisterService>().ExpectedCashInOpenSessionAsync(_session, _ct));

        // 3. Every stock row has a ledger row: the ledger's net change per item equals what is on hand.
        var ledger = (await _host.Db.StockTransactions.AsNoTracking().Select(t => new { t.VariantId, t.QuantityChange }).ToListAsync(_ct))
            .GroupBy(t => t.VariantId).ToDictionary(g => g.Key, g => g.Sum(t => t.QuantityChange));
        Assert.Equal((18, 24), (ledger[_tee], ledger[_polo]));
    }

    private Task<Guid> PoVersionAsync(int id) => _host.Db.PurchaseOrders.AsNoTracking().Where(p => p.Id == id).Select(p => p.Version).SingleAsync(_ct);
}
