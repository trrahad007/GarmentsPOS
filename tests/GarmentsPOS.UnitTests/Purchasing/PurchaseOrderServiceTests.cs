using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.People;
using GarmentsPOS.Application.Features.Purchasing;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Purchasing;

public sealed class PurchaseOrderServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _supplier;
    private int _main;
    private int _productId;
    private int[] _variants = [];

    public async ValueTask InitializeAsync()
    {
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit]);
        _supplier = (await _host.Suppliers.SaveAsync(null, new SupplierInput { Name = "Dhaka Fabrics", PaymentTermsDays = 30 }, _ct)).Value;
        var category = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        _productId = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Tee", StyleCode = "TEE-1", CategoryId = category, DefaultSellingPrice = 500m }, _ct)).Value;
        var sizes = await _host.Db.Sizes.Where(s => s.Name == "S" || s.Name == "M" || s.Name == "L").Select(s => s.Id).ToListAsync(_ct);
        var navy = await _host.Db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).ToListAsync(_ct);
        await _host.Products.GenerateVariantsAsync(_productId, new GenerateVariantsInput { SizeIds = sizes, ColorIds = navy }, _ct);
        _variants = await _host.Db.ProductVariants.OrderBy(v => v.Id).Select(v => v.Id).ToArrayAsync(_ct);
        _main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private PurchaseOrderService Orders => _host.Scope.ServiceProvider.GetRequiredService<PurchaseOrderService>();

    private PurchaseOrderInput Input(params PurchaseOrderLineInput[] lines) =>
        new() { SupplierId = _supplier, WarehouseId = _main, ExpectedDeliveryDate = _host.Calendar.Today.AddDays(7), Notes = "Before Eid", Lines = lines };

    private async Task<int> CreateAsync(params PurchaseOrderLineInput[] lines)
    {
        var result = await Orders.SaveDraftAsync(null, Input(lines.Length == 0 ? [new(_variants[0], 10, 210.5m)] : lines), _ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Errors[0].Message : null);
        _host.Db.ChangeTracker.Clear();
        return result.Value;
    }

    [Fact]
    public async Task A_draft_gets_a_number_todays_date_and_server_computed_totals()
    {
        var id = await CreateAsync(new(_variants[0], 10, 210.5m), new(_variants[1], 3, 99.995m), new(_variants[2], 0, 50m));

        var order = (await Orders.GetAsync(id, _ct))!;
        Assert.Matches(@"^PO-\d{4}-000001$", order.PoNumber);
        Assert.Equal(PurchaseOrderStatus.Draft, order.Status);
        Assert.Equal(_host.Calendar.Today, order.OrderDate);
        Assert.Equal(2, order.Lines.Count); // the 0-quantity line is dropped
        Assert.Equal(2105.00m + 299.99m, order.TotalAmount); // 3 × 99.995 = 299.985 → 299.99
        Assert.Equal(order.TotalAmount, order.Subtotal);
        Assert.Equal(13, order.Units);
    }

    [Fact]
    public async Task Editing_a_draft_replaces_its_lines_and_totals()
    {
        var id = await CreateAsync(new(_variants[0], 10, 200m), new(_variants[1], 5, 200m));
        var edit = (await Orders.GetForEditAsync(id, _ct))!;

        var result = await Orders.SaveDraftAsync(id, edit with { Lines = [new(_variants[0], 4, 250m), new(_variants[2], 6, 100m)] }, _ct);

        Assert.True(result.IsSuccess);
        var order = (await Orders.GetAsync(id, _ct))!;
        Assert.Equal([(_variants[0], 4), (_variants[2], 6)], order.Lines.Select(l => (l.VariantId, l.QuantityOrdered)).OrderBy(x => x.Item1));
        Assert.Equal(1600m, order.TotalAmount);
    }

    [Fact]
    public async Task A_stale_edit_is_refused()
    {
        var id = await CreateAsync();
        var stale = (await Orders.GetForEditAsync(id, _ct))!;
        Assert.True((await Orders.SaveDraftAsync(id, stale with { Notes = "first" }, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var second = await Orders.SaveDraftAsync(id, stale with { Notes = "second" }, _ct);

        Assert.Equal("po.changed", Assert.Single(second.Errors).Code);
    }

    [Theory]
    [InlineData(-1, 10.0, "po.quantity")]
    [InlineData(100_001, 10.0, "po.quantity")]
    [InlineData(1, -1.0, "po.cost")]
    [InlineData(1, 1.23456, "po.cost")]
    public async Task Invalid_lines_are_refused(int quantity, double cost, string error)
    {
        var result = await Orders.SaveDraftAsync(null, Input(new PurchaseOrderLineInput(_variants[0], quantity, (decimal)cost)), _ct);

        Assert.Equal(error, Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task Duplicate_inactive_and_unknown_items_are_refused()
    {
        var duplicate = await Orders.SaveDraftAsync(null, Input(new(_variants[0], 1, 1m), new(_variants[0], 2, 1m)), _ct);
        Assert.Equal("po.duplicate", Assert.Single(duplicate.Errors).Code);
        Assert.Contains("TEE-1-NVY-S", duplicate.Errors[0].Message, StringComparison.Ordinal);

        Assert.Equal("po.variant", (await Orders.SaveDraftAsync(null, Input(new PurchaseOrderLineInput(99_999, 1, 1m)), _ct)).Errors[0].Code);

        await _host.Db.ProductVariants.Where(v => v.Id == _variants[1]).ExecuteUpdateAsync(s => s.SetProperty(v => v.IsActive, false), _ct);
        Assert.Equal("po.inactive", (await Orders.SaveDraftAsync(null, Input(new PurchaseOrderLineInput(_variants[1], 1, 1m)), _ct)).Errors[0].Code);
        Assert.False(await _host.Db.PurchaseOrders.AnyAsync(_ct));
    }

    [Fact]
    public async Task Supplier_warehouse_and_date_are_checked()
    {
        await _host.Suppliers.SetActiveAsync(_supplier, false, _ct);
        Assert.Equal("po.supplier", (await Orders.SaveDraftAsync(null, Input(new PurchaseOrderLineInput(_variants[0], 1, 1m)), _ct)).Errors[0].Code);
        await _host.Suppliers.SetActiveAsync(_supplier, true, _ct);

        Assert.Equal("po.warehouse", (await Orders.SaveDraftAsync(null, Input(new PurchaseOrderLineInput(_variants[0], 1, 1m)) with { WarehouseId = 99_999 }, _ct)).Errors[0].Code);
        Assert.Equal("po.expected_date", (await Orders.SaveDraftAsync(null, Input(new PurchaseOrderLineInput(_variants[0], 1, 1m)) with { ExpectedDeliveryDate = _host.Calendar.Today.AddDays(-1) }, _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task Submitting_sends_a_draft_for_approval_and_locks_it()
    {
        var id = await CreateAsync();
        var version = (await Orders.GetAsync(id, _ct))!.Version;

        Assert.True((await Orders.SubmitAsync(id, version, _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        var order = (await Orders.GetAsync(id, _ct))!;
        Assert.Equal(PurchaseOrderStatus.PendingApproval, order.Status);
        Assert.NotNull(order.SubmittedAtLocal);
        var edit = (await Orders.GetForEditAsync(id, _ct))!;
        Assert.Equal("po.not_editable", (await Orders.SaveDraftAsync(id, edit, _ct)).Errors[0].Code);
        Assert.Equal("po.not_draft", (await Orders.SubmitAsync(id, order.Version, _ct)).Errors[0].Code);
    }

    [Fact]
    public async Task An_empty_draft_or_one_with_a_since_deactivated_item_cannot_be_submitted()
    {
        var empty = (await Orders.SaveDraftAsync(null, Input(), _ct)).Value;
        _host.Db.ChangeTracker.Clear();
        Assert.Equal("po.no_lines", (await Orders.SubmitAsync(empty, (await Orders.GetAsync(empty, _ct))!.Version, _ct)).Errors[0].Code);

        var id = await CreateAsync();
        await _host.Db.ProductVariants.Where(v => v.Id == _variants[0]).ExecuteUpdateAsync(s => s.SetProperty(v => v.IsActive, false), _ct);
        var result = await Orders.SubmitAsync(id, (await Orders.GetAsync(id, _ct))!.Version, _ct);
        Assert.Equal("po.inactive", Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task Purchase_orders_never_change_stock()
    {
        var id = await CreateAsync(new PurchaseOrderLineInput(_variants[0], 50, 100m));
        await Orders.SubmitAsync(id, (await Orders.GetAsync(id, _ct))!.Version, _ct);

        Assert.False(await _host.Db.StockTransactions.AnyAsync(_ct));
        Assert.False(await _host.Db.StockBalances.AnyAsync(_ct));
        Assert.DoesNotContain(typeof(PurchaseOrderService).GetConstructors().Single().GetParameters(), p => p.ParameterType == typeof(StockService));
    }

    [Fact]
    public async Task Purchase_orders_are_never_deleted()
    {
        var id = await CreateAsync();
        _host.Db.PurchaseOrders.Remove(await _host.Db.PurchaseOrders.SingleAsync(p => p.Id == id, _ct));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _host.Db.SaveChangesAsync(_ct));
    }

    [Fact]
    public async Task Suppliers_and_variants_on_orders_cannot_be_removed()
    {
        await CreateAsync();

        Assert.Equal("supplier.has_orders", (await _host.Suppliers.DeleteAsync(_supplier, _ct)).Errors[0].Code);
        Assert.Equal("variant.has_stock", (await _host.Products.RemoveVariantAsync(_productId, _variants[0], _ct)).Errors[0].Code);
        Assert.True((await _host.Products.RemoveVariantAsync(_productId, _variants[2], _ct)).IsSuccess);
    }

    [Fact]
    public async Task The_list_filters_by_status_supplier_and_search()
    {
        var first = await CreateAsync();
        await CreateAsync();
        await Orders.SubmitAsync(first, (await Orders.GetAsync(first, _ct))!.Version, _ct);

        Assert.Equal(2, (await Orders.ListAsync(new PurchaseOrderQuery(), _ct)).TotalCount);
        Assert.Single((await Orders.ListAsync(new PurchaseOrderQuery(Status: PurchaseOrderStatus.PendingApproval), _ct)).Items);
        Assert.Equal(2, (await Orders.ListAsync(new PurchaseOrderQuery("Dhaka"), _ct)).TotalCount);
        Assert.Single((await Orders.ListAsync(new PurchaseOrderQuery("000002"), _ct)).Items);
        Assert.Equal(2, (await Orders.ListAsync(new PurchaseOrderQuery(SupplierId: _supplier), _ct)).TotalCount);
        Assert.Equal(0, (await Orders.ListAsync(new PurchaseOrderQuery(SupplierId: _supplier + 1), _ct)).TotalCount);
    }

    [Fact]
    public async Task The_list_filters_by_order_date_inclusively_and_swaps_reversed_dates()
    {
        var older = await CreateAsync();
        await CreateAsync(); // today, 11 Dec
        await _host.Db.PurchaseOrders.Where(p => p.Id == older).ExecuteUpdateAsync(s => s.SetProperty(p => p.OrderDate, new DateOnly(2026, 12, 1)), _ct);

        async Task<int> CountAsync(DateOnly? from, DateOnly? to) =>
            (await Orders.ListAsync(new PurchaseOrderQuery(From: from, To: to), _ct)).TotalCount;

        Assert.Equal(2, await CountAsync(null, null));
        Assert.Equal(1, await CountAsync(new DateOnly(2026, 12, 2), null));
        Assert.Equal(1, await CountAsync(null, new DateOnly(2026, 12, 1)));
        Assert.Equal(2, await CountAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 11)));
        Assert.Equal(1, await CountAsync(new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 11)));
        Assert.Equal(2, await CountAsync(new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 1))); // reversed: swapped
        Assert.Equal(0, await CountAsync(new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 10)));
    }

    [Fact]
    public async Task Orderable_variants_suggest_the_average_cost()
    {
        await _host.Db.ProductVariants.Where(v => v.Id == _variants[1]).ExecuteUpdateAsync(s => s.SetProperty(v => v.AverageCost, 187.25m), _ct);

        var variants = await Orders.OrderableVariantsAsync(_productId, _ct);

        Assert.Equal(["TEE-1-NVY-S", "TEE-1-NVY-M", "TEE-1-NVY-L"], variants.Select(v => v.Sku));
        Assert.Equal(187.25m, variants[1].SuggestedCost);
    }
}
