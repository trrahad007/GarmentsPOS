using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.UnitTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GarmentsPOS.UnitTests.Inventory;

/// <summary>Stock adjustments (INV-05): request, someone else approves, stock and rejections follow.</summary>
public sealed class StockAdjustmentServiceTests : IAsyncLifetime
{
    private readonly IdentityTestHost _host = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private int _main;
    private int _back;
    private int _reason;
    private List<(int Id, string Sku)> _items = [];

    public async ValueTask InitializeAsync()
    {
        await _host.RoleSeeder.SeedAsync();
        await _host.ReferenceSeeder.SeedAsync(_ct);
        _host.User.Permissions.UnionWith([Permissions.Catalog.Manage, Permissions.Catalog.VariantsManage, Permissions.Catalog.PricesEdit, Permissions.Inventory.OpeningBalance]);
        var category = await _host.Db.Categories.Where(c => c.SizeGroup == SizeGroup.Alpha).Select(c => c.Id).FirstAsync(_ct);
        var sizes = await _host.Db.Sizes.Where(s => s.Name == "M" || s.Name == "L").Select(s => s.Id).ToListAsync(_ct);
        var navy = await _host.Db.Colors.Where(c => c.Name == "Navy").Select(c => c.Id).ToListAsync(_ct);
        var tee = (await _host.Products.SaveAsync(null, new ProductInput { Name = "Tee", StyleCode = "TEE-1", CategoryId = category, DefaultSellingPrice = 500m }, _ct)).Value;
        await _host.Products.GenerateVariantsAsync(tee, new GenerateVariantsInput { SizeIds = sizes, ColorIds = navy }, _ct);
        _items = (await _host.Db.ProductVariants.Where(v => v.ProductId == tee).OrderBy(v => v.Id).Select(v => new { v.Id, v.Sku }).ToListAsync(_ct))
            .Select(v => (v.Id, v.Sku)).ToList();
        _main = await _host.Db.Warehouses.Where(w => w.IsDefault).Select(w => w.Id).SingleAsync(_ct);
        _back = await _host.Db.Warehouses.Where(w => !w.IsDefault).Select(w => w.Id).FirstAsync(_ct);
        Assert.True((await _host.Scope.ServiceProvider.GetRequiredService<OpeningStockService>()
            .PostAsync(new OpeningStockInput(_main, [new(_items[0].Id, 10, 300m), new(_items[1].Id, 4, 320m)]), _ct)).IsSuccess);
        _reason = await _host.Db.RejectionReasons.OrderBy(r => r.SortOrder).Select(r => r.Id).FirstAsync(_ct);
        ActAs(Roles.InventoryOfficer, "officer-1");
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private StockAdjustmentService Adjustments => _host.Scope.ServiceProvider.GetRequiredService<StockAdjustmentService>();

    private void ActAs(string role, string userId)
    {
        _host.User.UserId = userId;
        _host.User.Permissions.Clear();
        _host.User.Permissions.UnionWith(RolePermissionMap.For(role));
        _host.Db.ChangeTracker.Clear();
    }

    private Task<Guid> VersionAsync(int id) => _host.Db.StockAdjustments.Where(a => a.Id == id).Select(a => a.Version).SingleAsync(_ct);

    private Task<int> OnHandAsync(int variant, int? warehouse = null) =>
        _host.Scope.ServiceProvider.GetRequiredService<StockService>().GetOnHandAsync(variant, warehouse ?? _main, _ct);

    private static StockAdjustmentLineRequest L(string code, int change) => new(code, change);

    private StockAdjustmentRequest Request(StockAdjustmentReason reason, params StockAdjustmentLineRequest[] lines) =>
        new(_main, reason, "Monthly count", lines);

    [Fact]
    public async Task A_count_correction_posts_both_ways_at_average_cost_once_someone_else_approves()
    {
        var created = await Adjustments.CreateAsync(Request(StockAdjustmentReason.CountCorrection,
            L(_items[0].Sku.ToLowerInvariant(), -2), L(_items[1].Sku, 3), L("", 0)), _ct);
        Assert.True(created.IsSuccess, created.IsFailure ? created.Errors[0].Message : null);
        var pending = (await Adjustments.GetAsync(created.Value, _ct))!;
        Assert.StartsWith("ADJ-2026-", pending.AdjustmentNumber, StringComparison.Ordinal);
        Assert.Equal((StockAdjustmentStatus.PendingApproval, false, true), (pending.Status, pending.CanDecide, pending.IsOwnRequest));
        Assert.Equal((10, 4), (await OnHandAsync(_items[0].Id), await OnHandAsync(_items[1].Id)));
        Assert.Equal(StockAdjustmentErrors.Forbidden, (await Adjustments.ApproveAsync(created.Value, pending.Version, _ct)).Errors[0].Code);

        ActAs(Roles.Manager, "manager-1");
        Assert.True((await Adjustments.GetAsync(created.Value, _ct))!.CanDecide);
        Assert.True((await Adjustments.ApproveAsync(created.Value, await VersionAsync(created.Value), _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        Assert.Equal((8, 7), (await OnHandAsync(_items[0].Id), await OnHandAsync(_items[1].Id)));
        var moves = await _host.Db.StockTransactions.AsNoTracking().Where(t => t.SourceType == StockSourceType.StockAdjustment).OrderBy(t => t.VariantId).ToListAsync(_ct);
        Assert.Equal([(StockTransactionType.AdjustmentOut, -2, 300m), (StockTransactionType.AdjustmentIn, 3, 320m)],
            moves.Select(t => (t.TransactionType, t.QuantityChange, t.UnitCost ?? 0m)));
        var posted = (await Adjustments.GetAsync(created.Value, _ct))!;
        Assert.Equal((StockAdjustmentStatus.Approved, 360m), (posted.Status, posted.NetValue)); // −600 + 960
        Assert.Equal("adjustment.decided", (await Adjustments.ApproveAsync(created.Value, posted.Version, _ct)).Errors[0].Code);
        Assert.Empty(await _host.Scope.ServiceProvider.GetRequiredService<StockService>().FindMismatchesAsync(_ct));
    }

    [Fact]
    public async Task Requests_are_validated()
    {
        Assert.Equal("adjustment.notes", (await Adjustments.CreateAsync(new StockAdjustmentRequest(_main, StockAdjustmentReason.Other, " ", [new(_items[0].Sku, 1)]), _ct)).Errors[0].Code);
        Assert.Equal("adjustment.lines", (await Adjustments.CreateAsync(Request(StockAdjustmentReason.Other), _ct)).Errors[0].Code);
        Assert.Equal("adjustment.lines", (await Adjustments.CreateAsync(Request(StockAdjustmentReason.Other, L(_items[0].Sku, 0)), _ct)).Errors[0].Code);
        Assert.Equal("adjustment.lines", (await Adjustments.CreateAsync(Request(StockAdjustmentReason.Other, L(_items[0].Sku, 1), L(_items[0].Sku, 2)), _ct)).Errors[0].Code);
        Assert.Equal("adjustment.item", (await Adjustments.CreateAsync(Request(StockAdjustmentReason.Other, L("NOPE-1", 1)), _ct)).Errors[0].Code);
        Assert.Equal("adjustment.direction", (await Adjustments.CreateAsync(Request(StockAdjustmentReason.Found, L(_items[0].Sku, -1)), _ct)).Errors[0].Code);
        Assert.Equal("adjustment.direction", (await Adjustments.CreateAsync(Request(StockAdjustmentReason.LossOrTheft, L(_items[0].Sku, 1)), _ct)).Errors[0].Code);
        Assert.Equal(StockAdjustmentErrors.Insufficient, (await Adjustments.CreateAsync(Request(StockAdjustmentReason.LossOrTheft, L(_items[0].Sku, -11)), _ct)).Errors[0].Code);
        Assert.Equal(StockAdjustmentErrors.Insufficient, (await Adjustments.CreateAsync(new StockAdjustmentRequest(_back, StockAdjustmentReason.LossOrTheft, "Gone", [new(_items[0].Sku, -1)]), _ct)).Errors[0].Code);
        Assert.Equal("adjustment.rejection_reason", (await Adjustments.CreateAsync(new StockAdjustmentRequest(_main, StockAdjustmentReason.LossOrTheft, "Gone", [new(_items[0].Sku, -1)], _reason), _ct)).Errors[0].Code);
        Assert.Equal(0, await _host.Db.StockAdjustments.CountAsync(_ct));

        ActAs(Roles.SalesEmployee, "sales-1");
        Assert.Equal(StockAdjustmentErrors.Forbidden, (await Adjustments.CreateAsync(Request(StockAdjustmentReason.Found, L(_items[0].Sku, 1)), _ct)).Errors[0].Code);
        Assert.Null(await Adjustments.GetFormAsync(_ct));
    }

    [Fact]
    public async Task Damaged_goods_can_be_held_in_the_rejections_register()
    {
        var id = (await Adjustments.CreateAsync(new StockAdjustmentRequest(_main, StockAdjustmentReason.Damage, "Roof leak", [new(_items[0].Sku, -3)], _reason), _ct)).Value;
        ActAs(Roles.Manager, "manager-1");
        Assert.True((await Adjustments.ApproveAsync(id, await VersionAsync(id), _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();

        Assert.Equal(7, await OnHandAsync(_items[0].Id));
        var rejection = await _host.Db.Rejections.AsNoTracking().SingleAsync(_ct);
        Assert.Equal((RejectionSource.StockAdjustment, id, 3, _main, RejectionDisposition.Pending),
            (rejection.SourceType, rejection.SourceId, rejection.Quantity, rejection.WarehouseId, rejection.Disposition));
        var listed = Assert.Single((await _host.Scope.ServiceProvider.GetRequiredService<RejectionService>().ListAsync(new RejectionQuery(), _ct)).Items);
        Assert.StartsWith("ADJ-", listed.SourceNumber, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Approval_fails_cleanly_when_stock_has_gone_meanwhile_and_requesters_cannot_decide_their_own()
    {
        var id = (await Adjustments.CreateAsync(Request(StockAdjustmentReason.CountCorrection, L(_items[1].Sku, 5), L(_items[0].Sku, -9)), _ct)).Value;
        ActAs(Roles.Manager, "manager-1");
        var other = (await Adjustments.CreateAsync(Request(StockAdjustmentReason.LossOrTheft, L(_items[0].Sku, -5)), _ct)).Value;
        Assert.Equal(StockAdjustmentErrors.SelfApproval, (await Adjustments.ApproveAsync(other, await VersionAsync(other), _ct)).Errors[0].Code);
        Assert.Equal(StockAdjustmentErrors.SelfApproval, (await Adjustments.RejectAsync(other, await VersionAsync(other), "No", _ct)).Errors[0].Code);

        ActAs(Roles.Admin, "admin-1");
        Assert.True((await Adjustments.ApproveAsync(other, await VersionAsync(other), _ct)).IsSuccess); // 10 → 5
        _host.Db.ChangeTracker.Clear();
        var result = await Adjustments.ApproveAsync(id, await VersionAsync(id), _ct);
        Assert.Equal(StockAdjustmentErrors.Insufficient, result.Errors[0].Code);
        _host.Db.ChangeTracker.Clear();

        // Nothing of the refused adjustment stuck: not even its first (positive) line.
        Assert.Equal((5, 4), (await OnHandAsync(_items[0].Id), await OnHandAsync(_items[1].Id)));
        Assert.Equal(StockAdjustmentStatus.PendingApproval, (await Adjustments.GetAsync(id, _ct))!.Status);
        Assert.Equal("adjustment.reject_note", (await Adjustments.RejectAsync(id, await VersionAsync(id), "", _ct)).Errors[0].Code);
        Assert.Equal("adjustment.changed", (await Adjustments.RejectAsync(id, Guid.NewGuid(), "Recount", _ct)).Errors[0].Code);
        Assert.True((await Adjustments.RejectAsync(id, await VersionAsync(id), "Recount first", _ct)).IsSuccess);
        _host.Db.ChangeTracker.Clear();
        Assert.Equal(1, (await Adjustments.ListAsync(new StockAdjustmentQuery(StockAdjustmentStatus.Rejected), _ct)).TotalCount);
    }
}
