using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.Purchasing;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Purchasing;

/// <summary>Purchase returns (RET-02): goods from stock and goods rejected at receiving going back to the supplier.</summary>
public sealed class PurchaseReturnServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _tee;
    private int _main;
    private int _reason;
    private int _supplier;
    private int _receipts;

    public async ValueTask InitializeAsync()
    {
        await _host.RoleSeeder.SeedAsync();
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit, Permissions.Inventory.OpeningBalance]);
        var category = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        var m = await _host.Db.Sizes.Where(s => s.Name == "M").Select(s => s.Id).ToListAsync(_ct);
        var navy = await _host.Db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).ToListAsync(_ct);
        var tee = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Tee", StyleCode = "TEE-1", CategoryId = category, DefaultSellingPrice = 500m }, _ct)).Value;
        await _host.Products.GenerateVariantsAsync(tee, new GenerateVariantsInput { SizeIds = m, ColorIds = navy }, _ct);
        _tee = await _host.Db.ProductVariants.Where(v => v.ProductId == tee).Select(v => v.Id).SingleAsync(_ct);
        _main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        Assert.True((await _host.Scope.ServiceProvider.GetRequiredService<OpeningStockService>()
            .PostAsync(new OpeningStockInput(_main, [new(_tee, 10, 300m)]), _ct)).IsSuccess);
        _reason = await _host.Db.RejectionReasons.OrderBy(r => r.SortOrder).Select(r => r.Id).FirstAsync(_ct);
        var supplier = new Supplier { SupplierCode = "SUP-0001", SupplierName = "Dhaka Fabrics" };
        _host.Db.Suppliers.Add(supplier);
        await _host.Db.SaveChangesAsync(_ct);
        _supplier = supplier.Id;
        ActAs(Roles.InventoryOfficer);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private PurchaseReturnService Returns => _host.Scope.ServiceProvider.GetRequiredService<PurchaseReturnService>();

    private SupplierAccountService Accounts => _host.Scope.ServiceProvider.GetRequiredService<SupplierAccountService>();

    private void ActAs(string role, string userId = "user-1")
    {
        _host.User.UserId = userId;
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(role));
        _host.Db.ChangeTracker.Clear();
    }

    /// <summary>A receipt: 6 delivered at ৳250, 4 accepted (৳1,000 owed), 2 rejected and held in the rejections register.</summary>
    private async Task<(int Receipt, int Line, int Rejection)> ReceivedAsync(decimal paid = 0m)
    {
        var n = ++_receipts;
        var order = new PurchaseOrder { PoNumber = $"PO-2026-00000{n}", SupplierId = _supplier, WarehouseId = _main, OrderDate = new DateOnly(2026, 12, 10), Status = PurchaseOrderStatus.Received };
        order.Lines.Add(new PurchaseOrderLine { VariantId = _tee, QuantityOrdered = 6, UnitCost = 250m, QuantityReceived = 6, QuantityAccepted = 4 });
        _host.Db.PurchaseOrders.Add(order);
        await _host.Db.SaveChangesAsync(_ct);
        var receipt = new GoodsReceipt
        {
            GrnNumber = $"GRN-2026-00000{n}", PurchaseOrderId = order.Id, SupplierId = _supplier, WarehouseId = _main,
            ReceivedAt = _host.Clock.UtcNow, ReceivedOn = new DateOnly(2026, 12, 11), AcceptedTotal = 1000m, PaidAmount = paid,
        };
        receipt.Lines.Add(new GoodsReceiptLine { PurchaseOrderLineId = order.Lines[0].Id, VariantId = _tee, QuantityReceived = 6, QuantityAccepted = 4, QuantityRejected = 2, RejectionReasonId = _reason, UnitCost = 250m });
        _host.Db.GoodsReceipts.Add(receipt);
        await _host.Db.SaveChangesAsync(_ct);
        var rejection = new Rejection
        {
            VariantId = _tee, WarehouseId = _main, SourceType = RejectionSource.GoodsReceipt, SourceId = receipt.Id, SourceLineId = receipt.Lines[0].Id,
            Quantity = 2, RejectionReasonId = _reason, RejectedAt = _host.Clock.UtcNow,
        };
        _host.Db.Rejections.Add(rejection);
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.ChangeTracker.Clear();
        return (receipt.Id, receipt.Lines[0].Id, rejection.Id);
    }

    private Task<Guid> VersionAsync(int id) => _host.Db.PurchaseReturns.Where(r => r.Id == id).Select(r => r.Version).SingleAsync(_ct);

    private Task<int> OnHandAsync() => _host.Db.StockBalances.AsNoTracking().Where(b => b.VariantId == _tee).Select(b => b.QuantityOnHand).SingleAsync(_ct);

    [Fact]
    public async Task Approving_takes_goods_out_of_stock_credits_the_supplier_and_clears_the_rejections()
    {
        var (receipt, line, rejection) = await ReceivedAsync();

        var created = await Returns.CreateAsync(new PurchaseReturnRequest(receipt, [new(line, 3), new(line, 2, rejection)], "Colour runs after washing"), _ct);
        Assert.True(created.IsSuccess, created.IsFailure ? created.Errors[0].Message : null);
        var pending = (await Returns.GetAsync(created.Value, _ct))!;
        Assert.Equal((PurchaseReturnStatus.PendingApproval, 750m, 5), (pending.Status, pending.CreditAmount, pending.Quantity));
        Assert.StartsWith("PR-2026-", pending.ReturnNumber, StringComparison.Ordinal);
        Assert.False(pending.CanDecide); // inventory officers ask; managers decide
        Assert.Equal(10, await OnHandAsync());
        Assert.Equal(PurchaseReturnErrors.Forbidden, (await Returns.ApproveAsync(created.Value, pending.Version, _ct)).Errors[0].Code);

        ActAs(Roles.Manager, "manager-1");
        Assert.Equal(1000m, (await Accounts.GetAccountAsync(_supplier, _ct))!.TotalPayable);
        Assert.True((await Returns.ApproveAsync(created.Value, await VersionAsync(created.Value), _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        Assert.Equal(7, await OnHandAsync());
        var ledger = await _host.Db.StockTransactions.AsNoTracking().SingleAsync(t => t.TransactionType == StockTransactionType.PurchaseReturn, _ct);
        Assert.Equal((-3, (int?)created.Value, StockSourceType.PurchaseReturn, 250m), (ledger.QuantityChange, ledger.SourceId, ledger.SourceType, ledger.UnitCost));
        Assert.Equal(750m, await _host.Db.GoodsReceipts.Where(g => g.Id == receipt).Select(g => g.ReturnedAmount).SingleAsync(_ct));
        Assert.Equal(250m, (await Accounts.GetAccountAsync(_supplier, _ct))!.TotalPayable);
        var rej = await _host.Db.Rejections.AsNoTracking().SingleAsync(r => r.Id == rejection, _ct);
        Assert.Equal((0, RejectionDisposition.ReturnToSupplier), (rej.Outstanding, rej.Disposition));

        var statement = await Accounts.StatementAsync(_supplier, null, null, _ct);
        var entry = Assert.Single(statement!.Entries, e => e.Kind == SupplierStatementEntryKind.Return);
        Assert.Equal(750m, entry.Paid);
        Assert.Equal(250m, statement.ClosingBalance);

        // Nothing more from stock than was accepted; the receipt has one unit left to send back.
        var left = (await Returns.GetReturnableAsync(receipt, _ct))!;
        Assert.Equal(1, Assert.Single(left.Lines).Available);

        ActAs(Roles.InventoryOfficer);
        Assert.Equal("purchasereturn.reference", (await Returns.DispatchAsync(created.Value, await VersionAsync(created.Value), " ", _ct)).Errors[0].Code);
        Assert.True((await Returns.DispatchAsync(created.Value, await VersionAsync(created.Value), "Sundarban Courier 55120", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.Equal(PurchaseReturnStatus.Dispatched, (await Returns.GetAsync(created.Value, _ct))!.Status);
        Assert.Equal("purchasereturn.status", (await Returns.DispatchAsync(created.Value, await VersionAsync(created.Value), "Again", _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task Pending_returns_hold_their_goods_and_a_rejected_return_gives_them_back()
    {
        var (receipt, line, rejection) = await ReceivedAsync();

        Assert.Equal("purchasereturn.reason", (await Returns.CreateAsync(new PurchaseReturnRequest(receipt, [new(line, 1)], " "), _ct)).Errors[0].Code);
        Assert.Equal("purchasereturn.lines", (await Returns.CreateAsync(new PurchaseReturnRequest(receipt, [new(line, 0)], "Faulty"), _ct)).Errors[0].Code);
        Assert.Equal("purchasereturn.quantity", (await Returns.CreateAsync(new PurchaseReturnRequest(receipt, [new(line, 5)], "Faulty"), _ct)).Errors[0].Code);
        Assert.Equal("purchasereturn.quantity", (await Returns.CreateAsync(new PurchaseReturnRequest(receipt, [new(line, 3, rejection)], "Faulty"), _ct)).Errors[0].Code);

        var first = (await Returns.CreateAsync(new PurchaseReturnRequest(receipt, [new(line, 4), new(line, 2, rejection)], "Faulty"), _ct)).Value;
        Assert.Empty((await Returns.GetReturnableAsync(receipt, _ct))!.Lines);
        Assert.Equal("purchasereturn.quantity", (await Returns.CreateAsync(new PurchaseReturnRequest(receipt, [new(line, 1)], "Again"), _ct)).Errors[0].Code);

        ActAs(Roles.Manager, "manager-1");
        Assert.Equal("purchasereturn.reject_reason", (await Returns.RejectAsync(first, await VersionAsync(first), "", _ct)).Errors[0].Code);
        Assert.Equal("purchasereturn.changed", (await Returns.RejectAsync(first, Guid.NewGuid(), "Supplier won't take them", _ct)).Errors[0].Code);
        Assert.True((await Returns.RejectAsync(first, await VersionAsync(first), "Supplier won't take them", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.Equal("purchasereturn.decided", (await Returns.ApproveAsync(first, await VersionAsync(first), _ct)).Errors[0].Code);

        Assert.Equal([4, 2], (await Returns.GetReturnableAsync(receipt, _ct))!.Lines.Select(l => l.Available));
        Assert.Equal(10, await OnHandAsync());
        Assert.Equal(0m, await _host.Db.GoodsReceipts.Where(g => g.Id == receipt).Select(g => g.ReturnedAmount).SingleAsync(_ct));
    }

    [Fact]
    public async Task Approval_fails_cleanly_when_the_goods_have_been_sold_meanwhile()
    {
        var (receipt, line, rejection) = await ReceivedAsync();
        var id = (await Returns.CreateAsync(new PurchaseReturnRequest(receipt, [new(line, 4), new(line, 2, rejection)], "Faulty"), _ct)).Value;
        await using (var sold = await _host.Db.Database.BeginTransactionAsync(_ct))
        {
            var stock = _host.Scope.ServiceProvider.GetRequiredService<StockService>();
            Assert.True((await stock.DecreaseAsync(new StockMovement(_tee, _main, 8, StockTransactionType.Sale, StockSourceType.Sale, 999, 1, 300m), _ct)).IsSuccess);
            await sold.CommitAsync(_ct);
        }

        _host.Db.ChangeTracker.Clear();

        ActAs(Roles.Manager, "manager-1");
        Assert.Equal("purchasereturn.stock", (await Returns.ApproveAsync(id, await VersionAsync(id), _ct)).Errors[0].Code);
        _host.Db.ChangeTracker.Clear();

        Assert.Equal(PurchaseReturnStatus.PendingApproval, (await Returns.GetAsync(id, _ct))!.Status);
        Assert.Equal(2, await OnHandAsync());
        Assert.Equal(0m, await _host.Db.GoodsReceipts.Where(g => g.Id == receipt).Select(g => g.ReturnedAmount).SingleAsync(_ct));
        Assert.Equal(2, (await _host.Db.Rejections.AsNoTracking().SingleAsync(r => r.Id == rejection, _ct)).Outstanding);
    }

    [Fact]
    public async Task A_return_from_a_paid_receipt_leaves_a_credit_that_lowers_what_can_be_paid()
    {
        var (paidReceipt, line, _) = await ReceivedAsync(paid: 1000m);
        var (openReceipt, _, _) = await ReceivedAsync();
        ActAs(Roles.Manager, "manager-1");
        var id = (await Returns.CreateAsync(new PurchaseReturnRequest(paidReceipt, [new(line, 2)], "Wrong shade"), _ct)).Value;
        Assert.True((await Returns.ApproveAsync(id, await VersionAsync(id), _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var account = (await Accounts.GetAccountAsync(_supplier, _ct))!;
        Assert.Equal((500m, 0m), (account.TotalPayable, account.UnusedCredit));
        Assert.Equal(openReceipt, Assert.Single(account.OpenReceipts).GoodsReceiptId);
        Assert.Equal((500m, 500m), (account.Credit, account.OpenReceipts.Sum(r => r.Outstanding) - account.TotalPayable));

        var cash = await _host.Db.PaymentMethods.Where(m => m.Code == "BANK").Select(m => m.Id).SingleAsync(_ct);
        var tooMuch = await Accounts.PayAsync(_supplier, new SupplierPaymentRequest(cash, 600m, "TX-1"), _ct);
        Assert.True(tooMuch.IsFailure);
        Assert.True((await Accounts.PayAsync(_supplier, new SupplierPaymentRequest(cash, 500m, "TX-2"), _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.Equal(0m, (await Accounts.GetAccountAsync(_supplier, _ct))!.TotalPayable);
    }

    [Fact]
    public async Task Self_approval_is_blocked_only_when_the_setting_is_on()
    {
        var (receipt, line, _) = await ReceivedAsync();
        ActAs(Roles.Manager, "manager-1");
        var id = (await Returns.CreateAsync(new PurchaseReturnRequest(receipt, [new(line, 1)], "Faulty"), _ct)).Value;
        _host.Db.Settings.Add(new Setting { Key = AppSettings.BlockPurchaseOrderSelfApproval, Value = "true" });
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.ChangeTracker.Clear();

        Assert.False((await Returns.GetAsync(id, _ct))!.CanDecide);
        Assert.Equal(PurchaseReturnErrors.SelfApproval, (await Returns.ApproveAsync(id, await VersionAsync(id), _ct)).Errors[0].Code);

        ActAs(Roles.Manager, "manager-2");
        Assert.True((await Returns.GetAsync(id, _ct))!.CanDecide);
        Assert.True((await Returns.ApproveAsync(id, await VersionAsync(id), _ct)).IsSuccess);
    }
}
