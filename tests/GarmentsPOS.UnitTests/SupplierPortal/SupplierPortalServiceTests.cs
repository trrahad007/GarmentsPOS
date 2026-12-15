using GarmentsPOS.Application.Features.SupplierPortal;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.SupplierPortal;

/// <summary>Supplier isolation and visibility (docs/BUSINESS_WORKFLOWS.md §7).</summary>
public sealed class SupplierPortalServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _mine;
    private int _theirs;
    private int _variant;
    private int _main;

    public async ValueTask InitializeAsync()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);
        var mine = new Supplier { SupplierCode = "SUP-0001", SupplierName = "Mine" };
        var theirs = new Supplier { SupplierCode = "SUP-0002", SupplierName = "Theirs" };
        var category = await _host.Db.Categories.FirstAsync(c => c.SizeGroup == SizeGroup.Alpha, _ct);
        var size = await _host.Db.Sizes.FirstAsync(s => s.Name == "M", _ct);
        var color = await _host.Db.Colors.FirstAsync(c => c.Name == "Navy", _ct);
        var product = new Product { Name = "Tee", StyleCode = "TEE-1", CategoryId = category.Id };
        product.Variants.Add(new ProductVariant { SizeId = size.Id, ColorId = color.Id, Sku = "TEE-1-NVY-M", Barcode = "2000000000011", AverageCost = 123.45m });
        _host.Db.AddRange(mine, theirs, product);
        await _host.Db.SaveChangesAsync(_ct);
        (_mine, _theirs, _variant) = (mine.Id, theirs.Id, product.Variants[0].Id);
        _main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        _host.User.SupplierId = _mine;
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private SupplierPortalService Portal => _host.Scope.ServiceProvider.GetRequiredService<SupplierPortalService>();

    private async Task<int> OrderAsync(int supplierId, PurchaseOrderStatus status, bool approved, int received = 0, string? notes = null)
    {
        var order = new PurchaseOrder
        {
            PoNumber = $"PO-2026-{Random.Shared.Next(100000, 999999)}", SupplierId = supplierId, WarehouseId = _main, OrderDate = new DateOnly(2026, 12, 15),
            Status = status, ApprovedAt = approved ? _host.Clock.UtcNow : null, TotalAmount = 1000m, Subtotal = 1000m,
            Notes = notes, ApprovalNote = notes, CancellationReason = status == PurchaseOrderStatus.Cancelled ? "Bought elsewhere" : null,
        };
        order.Lines.Add(new PurchaseOrderLine { VariantId = _variant, QuantityOrdered = 10, UnitCost = 100m, QuantityReceived = received, QuantityAccepted = received });
        _host.Db.PurchaseOrders.Add(order);
        await _host.Db.SaveChangesAsync(_ct);
        _host.Db.ChangeTracker.Clear();
        return order.Id;
    }

    [Fact]
    public async Task A_supplier_sees_only_its_own_orders_from_approval_on()
    {
        var approved = await OrderAsync(_mine, PurchaseOrderStatus.Approved, approved: true);
        var confirmed = await OrderAsync(_mine, PurchaseOrderStatus.SupplierConfirmed, approved: true);
        var cancelledAfterApproval = await OrderAsync(_mine, PurchaseOrderStatus.Cancelled, approved: true);
        var draft = await OrderAsync(_mine, PurchaseOrderStatus.Draft, approved: false);
        var pending = await OrderAsync(_mine, PurchaseOrderStatus.PendingApproval, approved: false);
        var rejected = await OrderAsync(_mine, PurchaseOrderStatus.Rejected, approved: false);
        var cancelledBeforeApproval = await OrderAsync(_mine, PurchaseOrderStatus.Cancelled, approved: false);
        var theirs = await OrderAsync(_theirs, PurchaseOrderStatus.Approved, approved: true);

        var list = await Portal.ListAsync(new SupplierOrderQuery(), _ct);

        Assert.Equal([approved, confirmed, cancelledAfterApproval], list.Items.Select(o => o.Id).Order());
        foreach (var hidden in new[] { draft, pending, rejected, cancelledBeforeApproval, theirs })
        {
            Assert.Null(await Portal.GetAsync(hidden, _ct));
        }

        Assert.NotNull(await Portal.GetAsync(approved, _ct));
    }

    [Fact]
    public async Task A_login_without_a_supplier_sees_nothing()
    {
        var approved = await OrderAsync(_mine, PurchaseOrderStatus.Approved, approved: true);
        _host.User.SupplierId = null;

        Assert.Equal(0, (await Portal.ListAsync(new SupplierOrderQuery(), _ct)).TotalCount);
        Assert.Null(await Portal.GetAsync(approved, _ct));
        Assert.Equal(0, (await Portal.SummaryAsync(_ct)).OpenOrders);
    }

    [Fact]
    public async Task Details_show_items_and_prices_but_no_internal_data()
    {
        var id = await OrderAsync(_mine, PurchaseOrderStatus.SupplierConfirmed, approved: true, notes: "Internal: haggle next time");

        var order = (await Portal.GetAsync(id, _ct))!;

        Assert.Equal(SupplierOrderStage.Confirmed, order.Stage);
        var line = Assert.Single(order.Lines);
        Assert.Equal(("TEE-1-NVY-M", "2000000000011", 10, 100m, 1000m), (line.Sku, line.Barcode, line.QuantityOrdered, line.UnitCost, line.LineTotal));
        // The supplier-facing model has no field for notes, approval notes, creators or average cost.
        var fields = typeof(SupplierOrderDetails).GetProperties().Select(p => p.Name).Concat(typeof(SupplierOrderLine).GetProperties().Select(p => p.Name)).ToList();
        Assert.DoesNotContain(fields, f => f.Contains("Note", StringComparison.Ordinal) || f.Contains("Average", StringComparison.Ordinal) || f.Contains("By", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_cancellation_reason_is_shown_only_for_cancelled_orders()
    {
        var cancelled = await OrderAsync(_mine, PurchaseOrderStatus.Cancelled, approved: true);

        Assert.Equal("Bought elsewhere", (await Portal.GetAsync(cancelled, _ct))!.CancellationReason);
        Assert.Equal(SupplierOrderStage.Cancelled, (await Portal.GetAsync(cancelled, _ct))!.Stage);
    }

    [Fact]
    public async Task The_summary_counts_open_orders_and_units_still_to_deliver()
    {
        await OrderAsync(_mine, PurchaseOrderStatus.Approved, approved: true);
        await OrderAsync(_mine, PurchaseOrderStatus.PartiallyReceived, approved: true, received: 4);
        await OrderAsync(_mine, PurchaseOrderStatus.Received, approved: true, received: 10);
        await OrderAsync(_theirs, PurchaseOrderStatus.Approved, approved: true);

        var summary = await Portal.SummaryAsync(_ct);

        Assert.Equal((1, 2, 2000m, 16), (summary.AwaitingConfirmation, summary.OpenOrders, summary.OpenOrdersValue, summary.UnitsToDeliver));
        Assert.Equal(3, summary.Recent.Count);
    }

    [Fact]
    public async Task Stage_and_number_filters_work()
    {
        var approved = await OrderAsync(_mine, PurchaseOrderStatus.Approved, approved: true);
        await OrderAsync(_mine, PurchaseOrderStatus.Received, approved: true, received: 10);
        var number = await _host.Db.PurchaseOrders.Where(p => p.Id == approved).Select(p => p.PoNumber).SingleAsync(_ct);

        Assert.Equal(approved, Assert.Single((await Portal.ListAsync(new SupplierOrderQuery(Stage: SupplierOrderStage.AwaitingYourConfirmation), _ct)).Items).Id);
        Assert.Equal(approved, Assert.Single((await Portal.ListAsync(new SupplierOrderQuery(number[^6..]), _ct)).Items).Id);
    }

    [Theory]
    [InlineData(PurchaseOrderStatus.Draft)]
    [InlineData(PurchaseOrderStatus.PendingApproval)]
    [InlineData(PurchaseOrderStatus.Rejected)]
    public void Pre_approval_states_have_no_supplier_stage(PurchaseOrderStatus status) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SupplierOrderStages.From(status));
}
