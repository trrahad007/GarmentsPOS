using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Features.Purchasing;
using GarmentsPOS.Application.Features.Reports;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Purchasing;

/// <summary>Goods receiving with inspection (PUR-04; docs/BUSINESS_WORKFLOWS.md §1 steps 6–7).</summary>
public sealed class GoodsReceiptServiceTests : IAsyncLifetime
{
    private const string Password = "Garments2026";
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _supplier;
    private int _main;
    private int _medium;
    private int _large;
    private int _damaged;
    private string _clerk = "";
    private string _manager = "";

    public async ValueTask InitializeAsync()
    {
        await _host.RoleSeeder.SeedAsync();
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit]);
        _supplier = (await _host.Suppliers.SaveAsync(null, new SupplierInput { Name = "Dhaka Fabrics", PaymentTermsDays = 30 }, _ct)).Value;
        var category = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        var product = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Tee", StyleCode = "TEE-1", CategoryId = category, DefaultSellingPrice = 500m }, _ct)).Value;
        var sizes = await _host.Db.Sizes.Where(s => s.Name == "M" || s.Name == "L").Select(s => s.Id).ToListAsync(_ct);
        var navy = await _host.Db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).ToListAsync(_ct);
        await _host.Products.GenerateVariantsAsync(product, new GenerateVariantsInput { SizeIds = sizes, ColorIds = navy }, _ct);
        _medium = await _host.Db.ProductVariants.Where(v => v.Sku.EndsWith("-M")).Select(v => v.Id).SingleAsync(_ct);
        _large = await _host.Db.ProductVariants.Where(v => v.Sku.EndsWith("-L")).Select(v => v.Id).SingleAsync(_ct);
        _main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        _damaged = await _host.Db.RejectionReasons.Where(r => r.Name == "Damaged").Select(r => r.Id).SingleAsync(_ct);

        _clerk = await UserAsync("clerk", Roles.InventoryOfficer);
        _manager = await UserAsync("manager", Roles.Manager);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private PurchaseOrderService Orders => _host.Scope.ServiceProvider.GetRequiredService<PurchaseOrderService>();

    private GoodsReceiptService Receipts => _host.Scope.ServiceProvider.GetRequiredService<GoodsReceiptService>();

    private async Task<string> UserAsync(string userName, string role)
    {
        var user = new ApplicationUser { UserName = userName, Email = userName + "@shop.test", FullName = userName, IsActive = true };
        Assert.True((await _host.Users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await _host.Users.AddToRoleAsync(user, role)).Succeeded);
        return user.Id;
    }

    /// <summary>10 × M at ৳200 and 5 × L at ৳300, approved (and optionally declined/cancelled).</summary>
    private async Task<int> ApprovedOrderAsync()
    {
        _host.User.UserId = _clerk;
        var id = (await Orders.SaveDraftAsync(null, new PurchaseOrderInput
        {
            SupplierId = _supplier, WarehouseId = _main, Lines = [new(_medium, 10, 200m), new(_large, 5, 300m)],
        }, _ct)).Value;
        _host.Db.ChangeTracker.Clear();
        Assert.True((await Orders.SubmitAsync(id, await VersionAsync(id), _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        _host.User.UserId = _manager;
        Assert.True((await Orders.ApproveAsync(id, await VersionAsync(id), null, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        _host.User.UserId = _clerk;
        return id;
    }

    private Task<Guid> VersionAsync(int id) => _host.Db.PurchaseOrders.AsNoTracking().Where(p => p.Id == id).Select(p => p.Version).SingleAsync(_ct);

    private async Task<Dictionary<int, int>> LineIdsAsync(int orderId) =>
        await _host.Db.PurchaseOrderLines.AsNoTracking().Where(l => l.PurchaseOrderId == orderId).ToDictionaryAsync(l => l.VariantId, l => l.Id, _ct);

    private async Task<Result<int>> ReceiveAsync(int orderId, string? invoice = null, params (int Variant, int Accepted, int Rejected)[] lines)
    {
        var ids = await LineIdsAsync(orderId);
        var input = new GoodsReceiptInput
        {
            Version = await VersionAsync(orderId),
            SupplierInvoiceNumber = invoice,
            Lines = lines.Select(l => new GoodsReceiptLineInput(ids[l.Variant], l.Accepted, l.Rejected, l.Rejected > 0 ? _damaged : null, l.Rejected > 0 ? "Torn seam" : null)).ToList(),
        };
        var result = await Receipts.PostAsync(orderId, input, _ct);
        _host.Db.ChangeTracker.Clear();
        return result;
    }

    private Task<int> OnHandAsync(int variantId) =>
        _host.Db.StockBalances.AsNoTracking().Where(b => b.VariantId == variantId && b.WarehouseId == _main).Select(b => b.QuantityOnHand).SingleOrDefaultAsync(_ct);

    private Task<PurchaseOrder> OrderAsync(int id) => _host.Db.PurchaseOrders.AsNoTracking().Include(p => p.Lines).SingleAsync(p => p.Id == id, _ct);

    [Fact]
    public async Task Accepted_goods_go_into_stock_with_a_ledger_row_and_the_order_is_partly_received()
    {
        var orderId = await ApprovedOrderAsync();

        var result = await ReceiveAsync(orderId, "INV-77", (_medium, 6, 0));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        var receipt = await _host.Db.GoodsReceipts.AsNoTracking().Include(g => g.Lines).SingleAsync(_ct);
        Assert.Matches(@"^GRN-\d{4}-000001$", receipt.GrnNumber);
        Assert.Equal((orderId, _supplier, _main, "INV-77", 1200m, _clerk), (receipt.PurchaseOrderId, receipt.SupplierId, receipt.WarehouseId, receipt.SupplierInvoiceNumber, receipt.AcceptedTotal, receipt.ReceivedById));
        Assert.Equal(6, await OnHandAsync(_medium));
        var ledger = await _host.Db.StockTransactions.AsNoTracking().SingleAsync(_ct);
        Assert.Equal((StockTransactionType.GoodsReceipt, StockSourceType.GoodsReceipt, (int?)receipt.Id, (int?)receipt.Lines[0].Id, (decimal?)200m, 6),
            (ledger.TransactionType, ledger.SourceType, ledger.SourceId, ledger.SourceLineId, ledger.UnitCost, ledger.QuantityChange));

        var order = await OrderAsync(orderId);
        Assert.Equal(PurchaseOrderStatus.PartiallyReceived, order.Status);
        Assert.Equal((6, 6), order.Lines.Where(l => l.VariantId == _medium).Select(l => (l.QuantityReceived, l.QuantityAccepted)).Single());
    }

    [Fact]
    public async Task Rejected_goods_are_recorded_apart_from_stock_and_managers_are_told()
    {
        var orderId = await ApprovedOrderAsync();

        var result = await ReceiveAsync(orderId, null, (_medium, 8, 2), (_large, 5, 0));

        Assert.True(result.IsSuccess);
        Assert.Equal(8, await OnHandAsync(_medium));
        var rejection = await _host.Db.Rejections.AsNoTracking().SingleAsync(_ct);
        Assert.Equal((_medium, _main, RejectionSource.GoodsReceipt, result.Value, 2, _damaged, RejectionDisposition.Pending, "Torn seam"),
            (rejection.VariantId, rejection.WarehouseId, rejection.SourceType, rejection.SourceId, rejection.Quantity, rejection.RejectionReasonId, rejection.Disposition, rejection.Notes));
        var receipt = await _host.Db.GoodsReceipts.AsNoTracking().SingleAsync(_ct);
        Assert.Equal(8 * 200m + 5 * 300m, receipt.AcceptedTotal); // rejected goods aren't owed
        var message = Assert.Single(await _host.Db.Notifications.AsNoTracking().Where(n => n.UserId == _manager && n.Title.Contains("rejected")).ToListAsync(_ct));
        Assert.Equal($"/Purchasing/Receipts/{result.Value}", message.Link);
        Assert.Equal(NotificationSeverity.Warning, message.Severity);

        // Everything ordered has now been counted (accepted or rejected), so the order is received.
        Assert.Equal(PurchaseOrderStatus.Received, (await OrderAsync(orderId)).Status);
    }

    [Fact]
    public async Task A_rejection_needs_a_reason()
    {
        var orderId = await ApprovedOrderAsync();
        var ids = await LineIdsAsync(orderId);

        var result = await Receipts.PostAsync(orderId, new GoodsReceiptInput { Version = await VersionAsync(orderId), Lines = [new(ids[_medium], 8, 2)] }, _ct);

        Assert.Equal("grn.reason", result.Errors[0].Code);
        Assert.Empty(await _host.Db.GoodsReceipts.ToListAsync(_ct));
    }

    [Fact]
    public async Task Over_delivery_is_refused_including_across_receipts()
    {
        var orderId = await ApprovedOrderAsync();

        Assert.Equal("grn.over_delivery", (await ReceiveAsync(orderId, null, (_medium, 11, 0))).Errors[0].Code);
        Assert.True((await ReceiveAsync(orderId, null, (_medium, 7, 0))).IsSuccess);
        var again = await ReceiveAsync(orderId, null, (_medium, 3, 1));

        Assert.Equal("grn.over_delivery", again.Errors[0].Code);
        Assert.Contains("only 3 still to receive", again.Errors[0].Message, StringComparison.Ordinal);
        Assert.Equal(7, await OnHandAsync(_medium));
    }

    [Fact]
    public async Task A_fully_received_order_takes_no_more_receipts()
    {
        var orderId = await ApprovedOrderAsync();
        Assert.True((await ReceiveAsync(orderId, null, (_medium, 10, 0), (_large, 5, 0))).IsSuccess);

        var order = await OrderAsync(orderId);
        Assert.Equal(PurchaseOrderStatus.Received, order.Status);
        Assert.Equal("grn.not_receivable", (await ReceiveAsync(orderId, null, (_medium, 1, 0))).Errors[0].Code);
        Assert.False((await Receipts.GetFormAsync(orderId, _ct))!.CanReceive);
    }

    [Fact]
    public async Task The_average_cost_blends_existing_stock_with_the_receipt()
    {
        _host.User.Permissions.Add(Permissions.Inventory.OpeningBalance);
        var opening = _host.Scope.ServiceProvider.GetRequiredService<OpeningStockService>();
        Assert.True((await opening.PostAsync(new OpeningStockInput(_main, [new OpeningStockLine(_medium, 10, 100m)]), _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        var orderId = await ApprovedOrderAsync();

        Assert.True((await ReceiveAsync(orderId, null, (_medium, 10, 0))).IsSuccess);

        // (10 × 100 + 10 × 200) / 20; rejected goods would not count.
        Assert.Equal(150m, await _host.Db.ProductVariants.AsNoTracking().Where(v => v.Id == _medium).Select(v => v.AverageCost).SingleAsync(_ct));
        Assert.Equal(20, await OnHandAsync(_medium));
    }

    [Fact]
    public async Task Orders_not_approved_or_declined_or_cancelled_cannot_be_received()
    {
        _host.User.UserId = _clerk;
        var draft = (await Orders.SaveDraftAsync(null, new PurchaseOrderInput { SupplierId = _supplier, WarehouseId = _main, Lines = [new(_medium, 10, 200m)] }, _ct)).Value;
        _host.Db.ChangeTracker.Clear();
        var cancelled = await ApprovedOrderAsync();
        _host.User.UserId = _manager;
        Assert.True((await Orders.CancelAsync(cancelled, await VersionAsync(cancelled), "Not needed", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        var declined = await ApprovedOrderAsync();
        await _host.Db.PurchaseOrders.Where(p => p.Id == declined).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PurchaseOrderStatus.SupplierRejected), _ct);

        foreach (var id in new[] { draft, cancelled, declined })
        {
            Assert.Equal("grn.not_receivable", (await ReceiveAsync(id, null, (_medium, 1, 0))).Errors[0].Code);
        }

        Assert.Empty(await _host.Db.StockTransactions.ToListAsync(_ct));
    }

    [Fact]
    public async Task A_confirmed_order_can_be_received_too()
    {
        var orderId = await ApprovedOrderAsync();
        await _host.Db.PurchaseOrders.Where(p => p.Id == orderId).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PurchaseOrderStatus.SupplierConfirmed), _ct);

        Assert.True((await ReceiveAsync(orderId, null, (_large, 5, 0))).IsSuccess);
    }

    [Fact]
    public async Task A_stale_version_is_refused_and_nothing_changes()
    {
        var orderId = await ApprovedOrderAsync();
        var ids = await LineIdsAsync(orderId);

        var result = await Receipts.PostAsync(orderId, new GoodsReceiptInput { Version = Guid.NewGuid(), Lines = [new(ids[_medium], 5, 0)] }, _ct);

        Assert.Equal("grn.changed", result.Errors[0].Code);
        Assert.Equal(0, await OnHandAsync(_medium));
    }

    [Fact]
    public async Task A_supplier_invoice_is_received_only_once()
    {
        var orderId = await ApprovedOrderAsync();
        Assert.True((await ReceiveAsync(orderId, "CH-1001", (_medium, 5, 0))).IsSuccess);

        var again = await ReceiveAsync(orderId, " CH-1001 ", (_medium, 5, 0));

        Assert.Equal("grn.invoice", again.Errors[0].Code);
        Assert.Equal(5, await OnHandAsync(_medium));
    }

    [Fact]
    public async Task Empty_negative_and_foreign_lines_are_refused()
    {
        var orderId = await ApprovedOrderAsync();
        var otherOrder = await ApprovedOrderAsync();
        var version = await VersionAsync(orderId);
        var ids = await LineIdsAsync(orderId);
        var foreign = (await LineIdsAsync(otherOrder))[_medium];

        Assert.Equal("grn.empty", (await Receipts.PostAsync(orderId, new GoodsReceiptInput { Version = version, Lines = [new(ids[_medium], 0, 0)] }, _ct)).Errors[0].Code);
        Assert.Equal("grn.quantity", (await Receipts.PostAsync(orderId, new GoodsReceiptInput { Version = version, Lines = [new(ids[_medium], -1, 3, _damaged)] }, _ct)).Errors[0].Code);
        Assert.Equal("grn.line", (await Receipts.PostAsync(orderId, new GoodsReceiptInput { Version = version, Lines = [new(foreign, 1, 0)] }, _ct)).Errors[0].Code);
        Assert.Equal("grn.line", (await Receipts.PostAsync(orderId, new GoodsReceiptInput { Version = version, Lines = [new(ids[_medium], 1, 0), new(ids[_medium], 1, 0)] }, _ct)).Errors[0].Code);
        Assert.Empty(await _host.Db.GoodsReceipts.ToListAsync(_ct));
    }

    [Fact]
    public async Task If_stock_cannot_be_moved_nothing_is_saved()
    {
        var orderId = await ApprovedOrderAsync();
        await _host.Db.Warehouses.Where(w => w.Id == _main).ExecuteUpdateAsync(s => s.SetProperty(w => w.IsActive, false), _ct);

        var result = await ReceiveAsync(orderId, null, (_medium, 5, 1));

        Assert.True(result.IsFailure);
        Assert.Empty(await _host.Db.GoodsReceipts.ToListAsync(_ct));
        Assert.Empty(await _host.Db.Rejections.ToListAsync(_ct));
        var order = await OrderAsync(orderId);
        Assert.Equal(PurchaseOrderStatus.Approved, order.Status);
        Assert.All(order.Lines, l => Assert.Equal(0, l.QuantityReceived));
    }

    [Fact]
    public async Task Receipt_details_and_lists_show_what_was_accepted_and_rejected()
    {
        var orderId = await ApprovedOrderAsync();
        var id = (await ReceiveAsync(orderId, "INV-9", (_medium, 8, 2))).Value;

        var details = (await Receipts.GetAsync(id, _ct))!;
        Assert.Equal((10, 8, 2, 1600m, "clerk"), (details.UnitsReceived, details.UnitsAccepted, details.UnitsRejected, details.AcceptedTotal, details.ReceivedBy));
        var line = Assert.Single(details.Lines);
        Assert.Equal(("Damaged", "Torn seam"), (line.RejectionReason, line.InspectionNotes));

        var row = Assert.Single((await Receipts.ListAsync(new GoodsReceiptQuery("INV-9"), _ct)).Items);
        Assert.Equal((8, 2), (row.UnitsAccepted, row.UnitsRejected));
        Assert.Single(await Receipts.ForOrderAsync(orderId, _ct));
        Assert.Empty((await Receipts.ListAsync(new GoodsReceiptQuery("nothing-like-this"), _ct)).Items);
    }

    [Fact]
    public async Task The_list_filters_by_the_Dhaka_day_received()
    {
        var orderId = await ApprovedOrderAsync();
        var id = (await ReceiveAsync(orderId, "INV-7", (_medium, 3, 0))).Value;
        // 18:30 UTC on 10 Dec is 00:30 on 11 Dec in Dhaka: it belongs to the 11th.
        await _host.Db.GoodsReceipts.Where(g => g.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.ReceivedAt, new DateTime(2026, 12, 10, 18, 30, 0, DateTimeKind.Utc)), _ct);

        async Task<int> CountAsync(DateOnly? from, DateOnly? to) =>
            (await Receipts.ListAsync(new GoodsReceiptQuery(From: from, To: to), _ct)).TotalCount;

        Assert.Equal(1, await CountAsync(new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 11)));
        Assert.Equal(0, await CountAsync(null, new DateOnly(2026, 12, 10)));
        Assert.Equal(0, await CountAsync(new DateOnly(2026, 12, 12), null));
        Assert.Equal(1, await CountAsync(new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 5))); // reversed: swapped
    }

    // Purchase and supplier report (RPT-03): built from the same orders and receipts as the tests above.
    private PurchasingReportService PurchasingReport =>
        _host.Scope.ServiceProvider.GetRequiredService<PurchasingReportService>();

    private async Task<PurchasingReport> ReportAsync(int? supplierId = null)
    {
        var result = await PurchasingReport.GetAsync(new PurchasingReportQuery(DateRangePreset.ThisMonth, SupplierId: supplierId), _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        return result.Value;
    }

    [Fact]
    public async Task The_purchasing_report_totals_orders_receipts_and_refusals_by_supplier()
    {
        var orderId = await ApprovedOrderAsync(); // 10 × M at ৳200 + 5 × L at ৳300 = ৳3,500
        Assert.True((await ReceiveAsync(orderId, "INV-R1", (_medium, 8, 2), (_large, 5, 0))).IsSuccess);
        _host.User.Permissions.Add(Permissions.Reports.Purchasing);

        var report = await ReportAsync();

        var row = Assert.Single(report.Suppliers);
        Assert.Equal(("Dhaka Fabrics", 1, 3500m, 1, 3100m, 13, 2, 13.3m),
            (row.Supplier, row.Orders, row.Ordered, row.Receipts, row.Accepted, row.UnitsAccepted, row.UnitsRejected, row.RejectionRatePercent));
        Assert.Equal([new RejectionReasonTotal("Damaged", 2)], report.RejectionReasons);
        Assert.False(report.ShowsMoneyOwed); // inventory officers see purchasing, not balances
        Assert.Null(row.OwedNow);
        Assert.Null(report.Paid);

        _host.User.Permissions.Add(Permissions.Finance.BalancesView);
        var withMoney = await ReportAsync();
        Assert.Equal((0m, 3100m), (withMoney.Suppliers[0].Paid, withMoney.Suppliers[0].OwedNow));
        Assert.Empty((await ReportAsync(_supplier + 1)).Suppliers);
    }

    [Fact]
    public async Task The_purchasing_report_leaves_out_unapproved_orders_counts_cancelled_ones_apart_and_flags_late_deliveries()
    {
        var late = await ApprovedOrderAsync();
        await _host.Db.PurchaseOrders.Where(p => p.Id == late)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.ExpectedDeliveryDate, new DateOnly(2026, 12, 10)), _ct);
        Assert.True((await ReceiveAsync(late, "INV-L", (_medium, 10, 0))).IsSuccess);

        var cancelled = await ApprovedOrderAsync();
        _host.User.UserId = _manager;
        Assert.True((await Orders.CancelAsync(cancelled, await VersionAsync(cancelled), "Not needed", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        _host.User.UserId = _clerk;
        await Orders.SaveDraftAsync(null, new PurchaseOrderInput { SupplierId = _supplier, WarehouseId = _main, Lines = [new(_medium, 1, 200m)] }, _ct);
        _host.User.Permissions.Add(Permissions.Reports.Purchasing);

        var report = await ReportAsync();

        Assert.Equal((1, 3500m, 1, 1, 1), (report.Orders, report.Ordered, report.CancelledOrders, report.Receipts, report.LateReceipts));
    }

    [Fact]
    public async Task The_purchasing_report_needs_its_permission_and_a_sensible_range()
    {
        Assert.Equal("report.forbidden", (await PurchasingReport.GetAsync(new PurchasingReportQuery(), _ct)).Errors[0].Code);

        _host.User.Permissions.Add(Permissions.Reports.Purchasing);
        var reversed = await PurchasingReport.GetAsync(
            new PurchasingReportQuery(DateRangePreset.Custom, new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 1)), _ct);
        Assert.Equal("report.range", reversed.Errors[0].Code);
        Assert.False((await ReportAsync()).HasActivity);
    }
}
