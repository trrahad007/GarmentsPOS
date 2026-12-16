using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Features.Purchasing;
using GarmentsPOS.Application.Features.SupplierPortal;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.Infrastructure.Identity;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.SupplierPortal;

/// <summary>The supplier confirms or declines an approved order (SUP-02; docs/BUSINESS_WORKFLOWS.md §1 step 4).</summary>
public sealed class SupplierOrderResponseTests : IAsyncLifetime
{
    private const string Password = "Garments2026";
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _supplier;
    private int _other;
    private int _main;
    private int _variant;
    private string _clerk = "";
    private string _secondClerk = "";
    private string _manager = "";
    private string _portal = "";
    private string _otherPortal = "";

    public async ValueTask InitializeAsync()
    {
        await _host.RoleSeeder.SeedAsync();
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit]);
        _supplier = (await _host.Suppliers.SaveAsync(null, new SupplierInput { Name = "Dhaka Fabrics", PaymentTermsDays = 30 }, _ct)).Value;
        _other = (await _host.Suppliers.SaveAsync(null, new SupplierInput { Name = "Chattogram Knitwear", PaymentTermsDays = 30 }, _ct)).Value;
        var category = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        var product = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Tee", StyleCode = "TEE-1", CategoryId = category, DefaultSellingPrice = 500m }, _ct)).Value;
        var m = await _host.Db.Sizes.Where(s => s.Name == "M").Select(s => s.Id).ToListAsync(_ct);
        var navy = await _host.Db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).ToListAsync(_ct);
        await _host.Products.GenerateVariantsAsync(product, new GenerateVariantsInput { SizeIds = m, ColorIds = navy }, _ct);
        _variant = await _host.Db.ProductVariants.Select(v => v.Id).SingleAsync(_ct);
        _main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);

        _clerk = await UserAsync("clerk", Roles.InventoryOfficer);
        _secondClerk = await UserAsync("clerk.two", Roles.InventoryOfficer);
        _manager = await UserAsync("manager", Roles.Manager);
        _portal = await UserAsync("portal", Roles.Supplier, supplierId: _supplier);
        _otherPortal = await UserAsync("other.portal", Roles.Supplier, supplierId: _other);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private PurchaseOrderService Orders => _host.Scope.ServiceProvider.GetRequiredService<PurchaseOrderService>();

    private SupplierPortalService Portal => _host.Scope.ServiceProvider.GetRequiredService<SupplierPortalService>();

    private async Task<string> UserAsync(string userName, string role, int? supplierId = null)
    {
        var user = new ApplicationUser { UserName = userName, Email = userName + "@shop.test", FullName = userName, IsActive = true, SupplierId = supplierId };
        Assert.True((await _host.Users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await _host.Users.AddToRoleAsync(user, role)).Succeeded);
        return user.Id;
    }

    private void ActAsStaff(string userId)
    {
        _host.User.UserId = userId;
        _host.User.SupplierId = null;
    }

    private void ActAsSupplier(string userId, int supplierId)
    {
        _host.User.UserId = userId;
        _host.User.SupplierId = supplierId;
    }

    /// <summary>Raised by the clerk, submitted, and optionally approved by the manager.</summary>
    private async Task<int> OrderAsync(int supplierId, bool approve = true)
    {
        ActAsStaff(_clerk);
        var id = (await Orders.SaveDraftAsync(null, new PurchaseOrderInput { SupplierId = supplierId, WarehouseId = _main, Lines = [new(_variant, 10, 200m)] }, _ct)).Value;
        _host.Db.ChangeTracker.Clear();
        Assert.True((await Orders.SubmitAsync(id, await VersionAsync(id), _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        if (approve)
        {
            ActAsStaff(_manager);
            Assert.True((await Orders.ApproveAsync(id, await VersionAsync(id), null, _ct)).IsSuccess);
            _host.Db.ChangeTracker.Clear();
        }

        // Start each test with an empty inbox: only the answer's notifications are checked.
        await _host.Db.Notifications.ExecuteDeleteAsync(_ct);
        return id;
    }

    private Task<Guid> VersionAsync(int id) => _host.Db.PurchaseOrders.AsNoTracking().Where(p => p.Id == id).Select(p => p.Version).SingleAsync(_ct);

    private Task<PurchaseOrder> LoadAsync(int id) => _host.Db.PurchaseOrders.AsNoTracking().SingleAsync(p => p.Id == id, _ct);

    private Task<List<Notification>> NotificationsForAsync(string userId) =>
        _host.Db.Notifications.AsNoTracking().Where(n => n.UserId == userId).ToListAsync(_ct);

    [Fact]
    public async Task Confirming_records_who_and_when_and_tells_the_shop_once_each()
    {
        var id = await OrderAsync(_supplier);
        ActAsSupplier(_portal, _supplier);

        var result = await Portal.ConfirmAsync(id, await VersionAsync(id), _ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        var order = await LoadAsync(id);
        Assert.Equal(PurchaseOrderStatus.SupplierConfirmed, order.Status);
        Assert.Equal(_portal, order.SupplierRespondedById);
        Assert.Equal(_host.Clock.UtcNow, order.SupplierRespondedAt);
        Assert.Null(order.SupplierRejectionReason);

        // The creator is also an inventory officer: one message, not two.
        var creator = Assert.Single(await NotificationsForAsync(_clerk));
        Assert.Equal($"/Purchasing/Orders/{id}", creator.Link);
        Assert.Equal(NotificationSeverity.Success, creator.Severity);
        Assert.Contains("Dhaka Fabrics", creator.Message, StringComparison.Ordinal);
        Assert.Single(await NotificationsForAsync(_secondClerk));
        Assert.Single(await NotificationsForAsync(_manager));
        Assert.Empty(await NotificationsForAsync(_portal));
        Assert.Empty(await NotificationsForAsync(_otherPortal));
    }

    [Fact]
    public async Task Declining_needs_a_reason_and_passes_it_on()
    {
        var id = await OrderAsync(_supplier);
        ActAsSupplier(_portal, _supplier);
        var version = await VersionAsync(id);

        var blank = await Portal.DeclineAsync(id, version, "   ", _ct);
        var tooLong = await Portal.DeclineAsync(id, version, new string('x', PurchaseOrder.ReasonLength + 1), _ct);
        var declined = await Portal.DeclineAsync(id, version, "  Fabric out of stock until March ", _ct);

        Assert.Equal("supplierportal.reason", blank.Errors[0].Code);
        Assert.Equal("supplierportal.reason", tooLong.Errors[0].Code);
        Assert.True(declined.IsSuccess);
        var order = await LoadAsync(id);
        Assert.Equal(PurchaseOrderStatus.SupplierRejected, order.Status);
        Assert.Equal("Fabric out of stock until March", order.SupplierRejectionReason);
        var message = Assert.Single(await NotificationsForAsync(_manager));
        Assert.Equal(NotificationSeverity.Warning, message.Severity);
        Assert.Contains("Fabric out of stock until March", message.Message, StringComparison.Ordinal);

        var details = (await Portal.GetAsync(id, _ct))!;
        Assert.Equal((SupplierOrderStage.Declined, "Fabric out of stock until March", false), (details.Stage, details.DeclineReason, details.CanRespond));
    }

    [Fact]
    public async Task Another_suppliers_order_or_an_unapproved_one_is_not_found()
    {
        var theirs = await OrderAsync(_other);
        var pending = await OrderAsync(_supplier, approve: false);
        ActAsSupplier(_portal, _supplier);

        foreach (var id in new[] { theirs, pending })
        {
            var version = await VersionAsync(id);
            Assert.Equal("supplierportal.not_found", (await Portal.ConfirmAsync(id, version, _ct)).Errors[0].Code);
            Assert.Equal("supplierportal.not_found", (await Portal.DeclineAsync(id, version, "No", _ct)).Errors[0].Code);
        }

        Assert.Equal(PurchaseOrderStatus.Approved, (await LoadAsync(theirs)).Status);
        Assert.Equal(PurchaseOrderStatus.PendingApproval, (await LoadAsync(pending)).Status);
        Assert.Empty(await _host.Db.Notifications.ToListAsync(_ct));
    }

    [Fact]
    public async Task A_staff_login_cannot_answer_for_a_supplier()
    {
        var id = await OrderAsync(_supplier);
        ActAsStaff(_manager);

        Assert.Equal("supplierportal.not_found", (await Portal.ConfirmAsync(id, await VersionAsync(id), _ct)).Errors[0].Code);
        Assert.Equal(PurchaseOrderStatus.Approved, (await LoadAsync(id)).Status);
    }

    [Fact]
    public async Task An_order_is_answered_only_once()
    {
        var id = await OrderAsync(_supplier);
        ActAsSupplier(_portal, _supplier);
        Assert.True((await Portal.ConfirmAsync(id, await VersionAsync(id), _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var again = await Portal.DeclineAsync(id, await VersionAsync(id), "Changed my mind", _ct);

        Assert.Equal("supplierportal.not_awaiting", again.Errors[0].Code);
        Assert.Contains("already confirmed", again.Errors[0].Message, StringComparison.Ordinal);
        Assert.Equal(PurchaseOrderStatus.SupplierConfirmed, (await LoadAsync(id)).Status);
    }

    [Fact]
    public async Task A_cancelled_order_cannot_be_confirmed()
    {
        var id = await OrderAsync(_supplier);
        var seen = await VersionAsync(id);
        ActAsStaff(_manager);
        Assert.True((await Orders.CancelAsync(id, seen, "Bought elsewhere", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        ActAsSupplier(_portal, _supplier);

        var result = await Portal.ConfirmAsync(id, seen, _ct);

        Assert.Equal("supplierportal.not_awaiting", result.Errors[0].Code);
        Assert.Contains("cancelled", result.Errors[0].Message, StringComparison.Ordinal);
        Assert.Equal(PurchaseOrderStatus.Cancelled, (await LoadAsync(id)).Status);
    }

    [Fact]
    public async Task A_stale_version_is_refused()
    {
        var id = await OrderAsync(_supplier);
        ActAsSupplier(_portal, _supplier);

        var result = await Portal.ConfirmAsync(id, Guid.NewGuid(), _ct);

        Assert.Equal("supplierportal.changed", result.Errors[0].Code);
        Assert.Equal(PurchaseOrderStatus.Approved, (await LoadAsync(id)).Status);
    }

    [Fact]
    public async Task An_inactive_supplier_cannot_answer()
    {
        var id = await OrderAsync(_supplier);
        await _host.Db.Suppliers.Where(s => s.Id == _supplier).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false), _ct);
        ActAsSupplier(_portal, _supplier);

        Assert.Equal("supplierportal.not_found", (await Portal.ConfirmAsync(id, await VersionAsync(id), _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task Staff_see_the_answer_in_the_order_history_and_can_cancel_a_declined_order()
    {
        var id = await OrderAsync(_supplier);
        ActAsSupplier(_portal, _supplier);
        Assert.True((await Portal.DeclineAsync(id, await VersionAsync(id), "Price too low", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        ActAsStaff(_manager);

        var details = (await Orders.GetAsync(id, _ct))!;
        var answer = Assert.Single(details.History, h => h.What == "Declined by supplier");
        Assert.Equal(("portal (Dhaka Fabrics)", "Price too low"), (answer.By, answer.Note));
        Assert.Equal("Price too low", details.SupplierRejectionReason);

        Assert.True((await Orders.CancelAsync(id, details.Version, "Supplier declined", _ct)).IsSuccess);
    }
}
