using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Features.Purchasing;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Purchasing;

/// <summary>Approve, reject, cancel and short-close (PUR-02), with the notifications each sends.</summary>
public sealed class PurchaseOrderDecisionTests : IAsyncLifetime
{
    private const string Password = "Garments2026";
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _supplier;
    private int _main;
    private int _variant;
    private string _clerk = "";
    private string _managerA = "";
    private string _managerB = "";
    private string _portal = "";

    public async ValueTask InitializeAsync()
    {
        await _host.RoleSeeder.SeedAsync();
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit]);
        _supplier = (await _host.Suppliers.SaveAsync(null, new SupplierInput { Name = "Dhaka Fabrics", PaymentTermsDays = 30 }, _ct)).Value;
        var category = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        var product = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Tee", StyleCode = "TEE-1", CategoryId = category, DefaultSellingPrice = 500m }, _ct)).Value;
        var m = await _host.Db.Sizes.Where(s => s.Name == "M").Select(s => s.Id).ToListAsync(_ct);
        var navy = await _host.Db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).ToListAsync(_ct);
        await _host.Products.GenerateVariantsAsync(product, new GenerateVariantsInput { SizeIds = m, ColorIds = navy }, _ct);
        _variant = await _host.Db.ProductVariants.Select(v => v.Id).SingleAsync(_ct);
        _main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);

        _clerk = await UserAsync("clerk", Roles.InventoryOfficer);
        _managerA = await UserAsync("manager.a", Roles.Manager);
        _managerB = await UserAsync("manager.b", Roles.Manager);
        await UserAsync("manager.off", Roles.Manager, active: false);
        _portal = await UserAsync("portal", Roles.Supplier, supplierId: _supplier);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private PurchaseOrderService Orders => _host.Scope.ServiceProvider.GetRequiredService<PurchaseOrderService>();

    private async Task<string> UserAsync(string userName, string role, bool active = true, int? supplierId = null)
    {
        var user = new ApplicationUser { UserName = userName, Email = userName + "@shop.test", FullName = userName, IsActive = active, SupplierId = supplierId };
        Assert.True((await _host.Users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await _host.Users.AddToRoleAsync(user, role)).Succeeded);
        return user.Id;
    }

    private void ActAs(string userId) => _host.User.UserId = userId;

    /// <summary>A purchase order created and submitted by the clerk.</summary>
    private async Task<int> SubmittedAsync()
    {
        ActAs(_clerk);
        var id = (await Orders.SaveDraftAsync(null, new PurchaseOrderInput { SupplierId = _supplier, WarehouseId = _main, Lines = [new(_variant, 10, 200m)] }, _ct)).Value;
        _host.Db.ChangeTracker.Clear();
        Assert.True((await Orders.SubmitAsync(id, await VersionAsync(id), _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        return id;
    }

    private Task<Guid> VersionAsync(int id) => _host.Db.PurchaseOrders.AsNoTracking().Where(p => p.Id == id).Select(p => p.Version).SingleAsync(_ct);

    private Task<PurchaseOrder> OrderAsync(int id) => _host.Db.PurchaseOrders.AsNoTracking().SingleAsync(p => p.Id == id, _ct);

    private Task<List<Notification>> NotificationsForAsync(string userId) =>
        _host.Db.Notifications.AsNoTracking().Where(n => n.UserId == userId).OrderBy(n => n.Id).ToListAsync(_ct);

    [Fact]
    public async Task Submitting_notifies_every_active_manager_except_the_submitter()
    {
        await SubmittedAsync();

        var a = Assert.Single(await NotificationsForAsync(_managerA));
        Assert.Single(await NotificationsForAsync(_managerB));
        Assert.Empty(await NotificationsForAsync(_clerk));
        Assert.Equal(2, await _host.Db.Notifications.CountAsync(_ct)); // not the inactive manager
        Assert.Matches(@"^PO-\d{4}-\d{6} needs approval$", a.Title);
        Assert.Equal(Roles.Manager, a.Role);
        Assert.StartsWith("/Purchasing/Orders/", a.Link, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Approving_records_the_decision_and_tells_the_creator_and_the_supplier()
    {
        var id = await SubmittedAsync();
        ActAs(_managerA);

        var result = await Orders.ApproveAsync(id, await VersionAsync(id), "  OK for Eid stock ", _ct);

        Assert.True(result.IsSuccess);
        var order = await OrderAsync(id);
        Assert.Equal((PurchaseOrderStatus.Approved, _managerA, "OK for Eid stock"), (order.Status, order.ApprovedById, order.ApprovalNote));
        Assert.NotNull(order.ApprovedAt);
        Assert.Contains(await NotificationsForAsync(_clerk), n => n.Title.EndsWith("approved", StringComparison.Ordinal) && n.Severity == NotificationSeverity.Success);
        var supplierMessage = Assert.Single(await NotificationsForAsync(_portal));
        Assert.StartsWith("New purchase order", supplierMessage.Title, StringComparison.Ordinal);
        Assert.Equal($"/Supplier/Orders/{id}", supplierMessage.Link); // the supplier's own portal page, not the staff page

        var details = (await Orders.GetAsync(id, _ct))!;
        Assert.Equal("Approved", Assert.Single(details.History).What);
        Assert.Equal("manager.a", details.History[0].By);
    }

    [Fact]
    public async Task Only_pending_orders_can_be_decided_and_only_once()
    {
        var id = await SubmittedAsync();
        ActAs(_managerA);
        var version = await VersionAsync(id);
        Assert.True((await Orders.ApproveAsync(id, version, null, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        ActAs(_managerB); // a second manager acting on the page they loaded earlier
        Assert.Equal("po.wrong_status", (await Orders.ApproveAsync(id, version, null, _ct)).Errors[0].Code);
        Assert.Equal("po.wrong_status", (await Orders.RejectAsync(id, version, "Too late", _ct)).Errors[0].Code);

        ActAs(_clerk);
        var draft = (await Orders.SaveDraftAsync(null, new PurchaseOrderInput { SupplierId = _supplier, WarehouseId = _main, Lines = [new(_variant, 1, 1m)] }, _ct)).Value;
        _host.Db.ChangeTracker.Clear();
        ActAs(_managerA);
        Assert.Equal("po.wrong_status", (await Orders.ApproveAsync(draft, await VersionAsync(draft), null, _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task A_stale_page_cannot_decide()
    {
        var id = await SubmittedAsync();
        ActAs(_managerA);

        var result = await Orders.ApproveAsync(id, Guid.NewGuid(), null, _ct);

        Assert.Equal("po.changed", Assert.Single(result.Errors).Code);
        Assert.Equal(PurchaseOrderStatus.PendingApproval, (await OrderAsync(id)).Status);
    }

    [Fact]
    public async Task Rejecting_needs_a_reason_and_returns_the_order_to_its_creator()
    {
        var id = await SubmittedAsync();
        ActAs(_managerA);
        Assert.Equal("po.reason", (await Orders.RejectAsync(id, await VersionAsync(id), "   ", _ct)).Errors[0].Code);

        Assert.True((await Orders.RejectAsync(id, await VersionAsync(id), "Price too high", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var order = await OrderAsync(id);
        Assert.Equal((PurchaseOrderStatus.Rejected, "Price too high", _managerA), (order.Status, order.ApprovalNote, order.RejectedById));
        Assert.Contains(await NotificationsForAsync(_clerk), n => n.Title.EndsWith("rejected", StringComparison.Ordinal) && n.Message.Contains("Price too high", StringComparison.Ordinal));
        Assert.Empty(await NotificationsForAsync(_portal)); // the supplier never saw it

        // The creator edits and resubmits: a fresh review, the old reason cleared.
        ActAs(_clerk);
        var edit = (await Orders.GetForEditAsync(id, _ct))!;
        Assert.True((await Orders.SaveDraftAsync(id, edit with { Lines = [new(_variant, 10, 150m)] }, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.True((await Orders.SubmitAsync(id, await VersionAsync(id), _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        order = await OrderAsync(id);
        Assert.Equal((PurchaseOrderStatus.PendingApproval, null, null), (order.Status, order.ApprovalNote, order.RejectedById));
    }

    [Fact]
    public async Task With_the_setting_on_nobody_approves_their_own_order()
    {
        _host.Db.Settings.Add(new Setting { Key = AppSettings.BlockPurchaseOrderSelfApproval, Value = "true" });
        await _host.Db.SaveChangesAsync(_ct);

        ActAs(_managerA);
        var id = (await Orders.SaveDraftAsync(null, new PurchaseOrderInput { SupplierId = _supplier, WarehouseId = _main, Lines = [new(_variant, 2, 10m)] }, _ct)).Value;
        _host.Db.ChangeTracker.Clear();
        await Orders.SubmitAsync(id, await VersionAsync(id), _ct);
        _host.Db.ChangeTracker.Clear();

        Assert.Equal("po.self_approval", (await Orders.ApproveAsync(id, await VersionAsync(id), null, _ct)).Errors[0].Code);
        ActAs(_managerB);
        Assert.True((await Orders.ApproveAsync(id, await VersionAsync(id), null, _ct)).IsSuccess);
    }

    [Fact]
    public async Task Without_the_setting_a_manager_may_approve_their_own_order()
    {
        ActAs(_managerA);
        var id = (await Orders.SaveDraftAsync(null, new PurchaseOrderInput { SupplierId = _supplier, WarehouseId = _main, Lines = [new(_variant, 2, 10m)] }, _ct)).Value;
        _host.Db.ChangeTracker.Clear();
        await Orders.SubmitAsync(id, await VersionAsync(id), _ct);
        _host.Db.ChangeTracker.Clear();

        Assert.True((await Orders.ApproveAsync(id, await VersionAsync(id), null, _ct)).IsSuccess);
    }

    [Fact]
    public async Task An_order_to_a_since_deactivated_supplier_cannot_be_approved()
    {
        var id = await SubmittedAsync();
        await _host.Suppliers.SetActiveAsync(_supplier, false, _ct);
        _host.Db.ChangeTracker.Clear();
        ActAs(_managerA);

        Assert.Equal("po.supplier", (await Orders.ApproveAsync(id, await VersionAsync(id), null, _ct)).Errors[0].Code);
        Assert.True((await Orders.RejectAsync(id, await VersionAsync(id), "Supplier closed", _ct)).IsSuccess);
    }

    [Fact]
    public async Task Cancelling_needs_a_reason_and_tells_the_supplier_only_if_it_had_seen_the_order()
    {
        var pending = await SubmittedAsync();
        ActAs(_managerA);
        Assert.Equal("po.reason", (await Orders.CancelAsync(pending, await VersionAsync(pending), null, _ct)).Errors[0].Code);
        Assert.True((await Orders.CancelAsync(pending, await VersionAsync(pending), "Duplicate order", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.Equal((PurchaseOrderStatus.Cancelled, "Duplicate order"), ((await OrderAsync(pending)).Status, (await OrderAsync(pending)).CancellationReason));
        Assert.Empty(await NotificationsForAsync(_portal));

        var approved = await SubmittedAsync();
        ActAs(_managerA);
        await Orders.ApproveAsync(approved, await VersionAsync(approved), null, _ct);
        _host.Db.ChangeTracker.Clear();
        Assert.True((await Orders.CancelAsync(approved, await VersionAsync(approved), "Bought elsewhere", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.Contains(await NotificationsForAsync(_portal), n => n.Title.EndsWith("cancelled", StringComparison.Ordinal) && n.Message.Contains("Bought elsewhere", StringComparison.Ordinal));

        Assert.Equal("po.not_cancellable", (await Orders.CancelAsync(approved, await VersionAsync(approved), "Again", _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task An_order_with_received_goods_cannot_be_cancelled_but_can_be_closed_short()
    {
        var id = await SubmittedAsync();
        ActAs(_managerA);
        await Orders.ApproveAsync(id, await VersionAsync(id), null, _ct);
        _host.Db.ChangeTracker.Clear();
        // Simulate a partial receipt (receiving is PUR-04).
        var order = await _host.Db.PurchaseOrders.Include(p => p.Lines).SingleAsync(p => p.Id == id, _ct);
        order.Status = PurchaseOrderStatus.PartiallyReceived;
        order.Lines[0].QuantityReceived = 4;
        order.Lines[0].QuantityAccepted = 4;
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.ChangeTracker.Clear();

        Assert.Equal("po.has_receipts", (await Orders.CancelAsync(id, await VersionAsync(id), "Changed mind", _ct)).Errors[0].Code);
        Assert.Equal("po.reason", (await Orders.ShortCloseAsync(id, await VersionAsync(id), "", _ct)).Errors[0].Code);
        Assert.True((await Orders.ShortCloseAsync(id, await VersionAsync(id), "Supplier out of XL", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var closed = await OrderAsync(id);
        Assert.Equal((PurchaseOrderStatus.Closed, "Supplier out of XL", _managerA), (closed.Status, closed.CloseReason, closed.ClosedById));
        Assert.False(await _host.Db.StockTransactions.AnyAsync(_ct));
    }

    [Fact]
    public async Task A_rolled_back_decision_sends_no_notifications()
    {
        var id = await SubmittedAsync();
        var before = await _host.Db.Notifications.CountAsync(_ct);
        ActAs(_managerA);

        var failed = await Orders.RejectAsync(id, Guid.NewGuid(), "Stale page", _ct);

        Assert.True(failed.IsFailure);
        Assert.Equal(before, await _host.Db.Notifications.CountAsync(_ct));
    }
}
