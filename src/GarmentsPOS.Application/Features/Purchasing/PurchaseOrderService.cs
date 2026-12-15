using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Purchasing;

/// <summary>
/// Purchase orders: draft, edit and submit for approval (PUR-01). Orders never touch stock (rule R3: this service
/// has no dependency on StockService). Totals are always recomputed here from quantities and unit costs.
/// Endpoint permissions (purchasing.po.view / purchasing.po.create) are enforced by the controller.
/// </summary>
public sealed class PurchaseOrderService(
    IApplicationDbContext db,
    IDocumentNumberGenerator numbers,
    IBusinessCalendar calendar,
    IClock clock,
    ICurrentUser currentUser,
    IUserNames userNames)
{
    public async Task<PagedResult<PurchaseOrderRow>> ListAsync(PurchaseOrderQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var orders = db.PurchaseOrders.AsNoTracking();
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            orders = orders.Where(p => p.PoNumber.Contains(search) || p.Supplier!.SupplierName.Contains(search) || p.Supplier.SupplierCode.Contains(search));
        }

        if (query.Status is { } status)
        {
            orders = orders.Where(p => p.Status == status);
        }

        if (query.SupplierId is { } supplierId)
        {
            orders = orders.Where(p => p.SupplierId == supplierId);
        }

        return await orders
            .OrderByDescending(p => p.OrderDate).ThenByDescending(p => p.Id)
            .Select(p => new PurchaseOrderRow(
                p.Id, p.PoNumber,
                p.Supplier == null ? "Removed supplier" : p.Supplier.SupplierName,
                p.Warehouse!.Name, p.OrderDate, p.ExpectedDeliveryDate, p.Status,
                p.Lines.Count, p.Lines.Sum(l => l.QuantityOrdered), p.TotalAmount))
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<PurchaseOrderDetails?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var order = await db.PurchaseOrders.AsNoTracking().Where(p => p.Id == id)
            .Select(p => new
            {
                p.Id, p.PoNumber, p.SupplierId,
                SupplierName = p.Supplier == null ? "Removed supplier" : p.Supplier.SupplierName,
                SupplierCode = p.Supplier == null ? "—" : p.Supplier.SupplierCode,
                SupplierPhone = p.Supplier == null ? null : p.Supplier.Phone,
                SupplierActive = p.Supplier != null && p.Supplier.IsActive,
                p.WarehouseId, WarehouseName = p.Warehouse!.Name, p.OrderDate, p.ExpectedDeliveryDate, p.Status,
                p.Subtotal, p.TotalAmount, p.Notes, p.CreatedById, p.CreatedAt, p.SubmittedById, p.SubmittedAt,
                p.ApprovalNote, p.SupplierRejectionReason, p.Version,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (order is null)
        {
            return null;
        }

        var lines = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.PurchaseOrderId == id)
            .OrderBy(l => l.Variant!.Product!.Name).ThenBy(l => l.Variant!.Color!.Name).ThenBy(l => l.Variant!.Size!.SortOrder)
            .Select(l => new
            {
                l.Id, l.VariantId,
                ProductId = l.Variant == null ? 0 : l.Variant.ProductId,
                ProductName = l.Variant == null ? "Removed item" : l.Variant.Product!.Name,
                Sku = l.Variant == null ? "—" : l.Variant.Sku,
                ColorName = l.Variant == null ? "" : l.Variant.Color!.Name,
                SizeName = l.Variant == null ? "" : l.Variant.Size!.Name,
                l.QuantityOrdered, l.UnitCost, l.QuantityReceived, l.QuantityAccepted,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var userIds = new[] { order.CreatedById, order.SubmittedById }.OfType<string>().ToList();
        var names = await userNames.GetAsync(userIds, cancellationToken).ConfigureAwait(false);
        string? Name(string? userId) => userId is null ? null : names.GetValueOrDefault(userId);

        return new PurchaseOrderDetails(
            order.Id, order.PoNumber, order.SupplierId, order.SupplierName, order.SupplierCode, order.SupplierPhone, order.SupplierActive,
            order.WarehouseId, order.WarehouseName, order.OrderDate, order.ExpectedDeliveryDate, order.Status, order.Subtotal, order.TotalAmount,
            order.Notes, Name(order.CreatedById), calendar.ToLocalTime(order.CreatedAt), Name(order.SubmittedById),
            order.SubmittedAt is { } submitted ? calendar.ToLocalTime(submitted) : null,
            order.ApprovalNote, order.SupplierRejectionReason, order.Version,
            lines.Select(l => new OrderLineView(l.Id, l.VariantId, l.ProductId, l.ProductName, l.Sku, l.ColorName, l.SizeName,
                l.QuantityOrdered, l.UnitCost, PurchaseOrderLine.LineTotal(l.QuantityOrdered, l.UnitCost), l.QuantityReceived, l.QuantityAccepted)).ToList());
    }

    /// <summary>Active suppliers and warehouses (plus the order's current ones, even if since deactivated) and active products.</summary>
    public async Task<PurchaseOrderFormOptions> FormOptionsAsync(int? currentSupplierId = null, int? currentWarehouseId = null, CancellationToken cancellationToken = default)
    {
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => s.IsActive || s.Id == currentSupplierId)
            .OrderBy(s => s.SupplierName)
            .Select(s => new OrderOption(s.Id, s.SupplierName, s.SupplierCode))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var warehouses = await db.Warehouses.AsNoTracking().Where(w => w.IsActive || w.Id == currentWarehouseId)
            .OrderByDescending(w => w.IsDefault).ThenBy(w => w.Name)
            .Select(w => new OrderOption(w.Id, w.Name, w.Code))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().Where(p => p.IsActive && p.Variants.Any(v => v.IsActive))
            .OrderBy(p => p.Name)
            .Select(p => new ProductOption(p.Id, p.Name, p.StyleCode, p.Category!.Name))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new PurchaseOrderFormOptions(suppliers, warehouses, products);
    }

    /// <summary>A product's active variants, for adding to an order.</summary>
    public async Task<IReadOnlyList<OrderableVariant>> OrderableVariantsAsync(int productId, CancellationToken cancellationToken = default) =>
        await db.ProductVariants.AsNoTracking()
            .Where(v => v.ProductId == productId && v.IsActive && v.Product!.IsActive)
            .OrderBy(v => v.Color!.Name).ThenBy(v => v.Size!.SortOrder).ThenBy(v => v.Size!.Name)
            .Select(v => new OrderableVariant(v.Id, v.Sku, v.Product!.Name, v.Color!.Name, v.Size!.Name, v.AverageCost))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<PurchaseOrderInput?> GetForEditAsync(int id, CancellationToken cancellationToken = default)
    {
        var order = await db.PurchaseOrders.AsNoTracking().Where(p => p.Id == id)
            .Select(p => new { p.SupplierId, p.WarehouseId, p.ExpectedDeliveryDate, p.Notes, p.Version, p.Status })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (order is null)
        {
            return null;
        }

        var lines = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.PurchaseOrderId == id)
            .OrderBy(l => l.Id)
            .Select(l => new PurchaseOrderLineInput(l.VariantId, l.QuantityOrdered, l.UnitCost))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new PurchaseOrderInput
        {
            SupplierId = order.SupplierId, WarehouseId = order.WarehouseId, ExpectedDeliveryDate = order.ExpectedDeliveryDate,
            Notes = order.Notes, Lines = lines, Version = order.Version,
        };
    }

    /// <summary>Describes variants for an order form (also inactive or removed ones already on the order).</summary>
    public async Task<IReadOnlyDictionary<int, OrderableVariant>> DescribeVariantsAsync(IReadOnlyCollection<int> variantIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(variantIds);
        var ids = variantIds.Distinct().ToList();
        return await db.ProductVariants.IgnoreQueryFilters().AsNoTracking().Where(v => ids.Contains(v.Id))
            .Select(v => new OrderableVariant(v.Id, v.Sku, v.Product!.Name, v.Color!.Name, v.Size!.Name, v.AverageCost))
            .ToDictionaryAsync(v => v.VariantId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Creates a draft (id null) or updates a draft/rejected order (which returns to draft). Returns its id.</summary>
    public async Task<Result<int>> SaveDraftAsync(int? id, PurchaseOrderInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        PurchaseOrder? order = null;
        if (id is { } existingId)
        {
            order = await db.PurchaseOrders.Include(p => p.Lines).SingleOrDefaultAsync(p => p.Id == existingId, cancellationToken).ConfigureAwait(false);
            if (order is null)
            {
                return Result<int>.Fail(NotFound);
            }

            if (!PurchaseOrderStatuses.IsEditable(order.Status))
            {
                return Fail("po.not_editable", $"{order.PoNumber} is {Describe(order.Status)} and can no longer be edited.");
            }

            if (order.Version != input.Version)
            {
                return Result<int>.Fail(ChangedElsewhere);
            }
        }

        var lines = input.Lines.Where(l => l.Quantity != 0).ToList();
        if (await ValidateAsync(input, lines, order, cancellationToken).ConfigureAwait(false) is { } error)
        {
            return Result<int>.Fail(error);
        }

        var notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (order is null)
        {
            order = new PurchaseOrder
            {
                PoNumber = await numbers.NextAsync(DocumentType.PurchaseOrder, cancellationToken).ConfigureAwait(false),
                OrderDate = calendar.Today,
            };
            db.PurchaseOrders.Add(order);
        }
        else
        {
            // Draft lines are replaced wholesale; nothing has been received against a draft.
            db.PurchaseOrderLines.RemoveRange(order.Lines);
            order.Lines.Clear();
            order.Status = PurchaseOrderStatus.Draft;
        }

        order.SupplierId = input.SupplierId!.Value;
        order.WarehouseId = input.WarehouseId!.Value;
        order.ExpectedDeliveryDate = input.ExpectedDeliveryDate;
        order.Notes = notes;
        foreach (var line in lines.OrderBy(l => l.VariantId))
        {
            order.Lines.Add(new PurchaseOrderLine { VariantId = line.VariantId, QuantityOrdered = line.Quantity, UnitCost = line.UnitCost });
        }

        order.Subtotal = order.Lines.Sum(l => PurchaseOrderLine.LineTotal(l.QuantityOrdered, l.UnitCost));
        order.TotalAmount = order.Subtotal;

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(order.Id);
    }

    /// <summary>Sends a draft for a manager's approval (Draft → PendingApproval).</summary>
    public async Task<Result> SubmitAsync(int id, Guid version, CancellationToken cancellationToken = default)
    {
        var order = await db.PurchaseOrders.Include(p => p.Lines).SingleOrDefaultAsync(p => p.Id == id, cancellationToken).ConfigureAwait(false);
        if (order is null)
        {
            return Result.Fail(NotFound);
        }

        if (order.Status != PurchaseOrderStatus.Draft)
        {
            return Result.Fail("po.not_draft", $"Only drafts can be submitted; {order.PoNumber} is {Describe(order.Status)}.");
        }

        if (order.Version != version)
        {
            return Result.Fail(ChangedElsewhere);
        }

        if (order.Lines.Count == 0)
        {
            return Result.Fail("po.no_lines", "Add at least one item before submitting.");
        }

        // Re-check what may have changed since the draft was saved.
        var input = new PurchaseOrderInput
        {
            SupplierId = order.SupplierId, WarehouseId = order.WarehouseId, ExpectedDeliveryDate = order.ExpectedDeliveryDate,
            Lines = order.Lines.Select(l => new PurchaseOrderLineInput(l.VariantId, l.QuantityOrdered, l.UnitCost)).ToList(),
        };
        if (await ValidateAsync(input, input.Lines, order, cancellationToken, submitting: true).ConfigureAwait(false) is { } error)
        {
            return Result.Fail(error);
        }

        order.Status = PurchaseOrderStatus.PendingApproval;
        order.SubmittedAt = clock.UtcNow;
        order.SubmittedById = currentUser.UserId;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public static string Describe(PurchaseOrderStatus status) => status switch
    {
        PurchaseOrderStatus.Draft => "a draft",
        PurchaseOrderStatus.PendingApproval => "waiting for approval",
        PurchaseOrderStatus.Approved => "approved",
        PurchaseOrderStatus.Rejected => "rejected",
        PurchaseOrderStatus.SupplierConfirmed => "confirmed by the supplier",
        PurchaseOrderStatus.SupplierRejected => "rejected by the supplier",
        PurchaseOrderStatus.PartiallyReceived => "partly received",
        PurchaseOrderStatus.Received => "received",
        PurchaseOrderStatus.Closed => "closed",
        PurchaseOrderStatus.Cancelled => "cancelled",
        _ => status.ToString(),
    };

    private async Task<Error?> ValidateAsync(
        PurchaseOrderInput input, IReadOnlyList<PurchaseOrderLineInput> lines, PurchaseOrder? existing, CancellationToken cancellationToken, bool submitting = false)
    {
        if (input.SupplierId is not { } supplierId)
        {
            return new Error("po.supplier", "Choose a supplier.");
        }

        var supplierActive = await db.Suppliers.Where(s => s.Id == supplierId).Select(s => (bool?)s.IsActive)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (supplierActive is not true)
        {
            return new Error("po.supplier", supplierActive is null ? "That supplier no longer exists." : "That supplier is inactive. Activate it or choose another supplier.");
        }

        if (input.WarehouseId is not { } warehouseId
            || !await db.Warehouses.AnyAsync(w => w.Id == warehouseId && (w.IsActive || (existing != null && w.Id == existing.WarehouseId && !submitting)), cancellationToken).ConfigureAwait(false))
        {
            return new Error("po.warehouse", "Choose an active warehouse to deliver to.");
        }

        var today = calendar.Today;
        if (input.ExpectedDeliveryDate is { } expected && expected < (existing?.OrderDate ?? today) && !submitting)
        {
            return new Error("po.expected_date", "The expected delivery date can't be before the order date.");
        }

        if (!submitting && input.Notes is { Length: > PurchaseOrder.NotesLength })
        {
            return new Error("po.notes", $"Use {PurchaseOrder.NotesLength} characters or fewer for notes.");
        }

        if (lines.Count == 0 && submitting)
        {
            return new Error("po.no_lines", "Add at least one item before submitting.");
        }

        if (lines.Count > PurchaseOrderLimits.MaxLines)
        {
            return new Error("po.too_many_lines", $"An order can have at most {PurchaseOrderLimits.MaxLines} items. Split it into several orders.");
        }

        if (lines.Any(l => l.Quantity is < 1 or > PurchaseOrderLimits.MaxQuantity))
        {
            return new Error("po.quantity", $"Quantities must be whole numbers from 1 to {PurchaseOrderLimits.MaxQuantity:N0}.");
        }

        if (lines.Any(l => l.UnitCost is < 0 or > PurchaseOrderLimits.MaxUnitCost || decimal.Round(l.UnitCost, 4) != l.UnitCost))
        {
            return new Error("po.cost", "Unit costs must be between 0 and 9,999,999.9999, with at most 4 decimal places.");
        }

        if (lines.GroupBy(l => l.VariantId).FirstOrDefault(g => g.Count() > 1) is { } duplicate)
        {
            var sku = await db.ProductVariants.IgnoreQueryFilters().Where(v => v.Id == duplicate.Key).Select(v => v.Sku).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            return new Error("po.duplicate", $"{sku ?? "An item"} appears more than once. Put its whole quantity on one line.");
        }

        var ids = lines.Select(l => l.VariantId).ToList();
        var variants = await db.ProductVariants.Where(v => ids.Contains(v.Id))
            .Select(v => new { v.Id, v.Sku, Active = v.IsActive && v.Product!.IsActive })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (variants.Count != ids.Count)
        {
            return new Error("po.variant", "Some items no longer exist in the catalog. Remove them and try again.");
        }

        if (variants.FirstOrDefault(v => !v.Active) is { } inactive)
        {
            return new Error("po.inactive", $"{inactive.Sku} is inactive and can't be ordered. Remove it or activate it in the catalog.");
        }

        return null;
    }

    private static Result<int> Fail(string code, string message) => Result<int>.Fail(code, message);

    private static readonly Error NotFound = new("po.not_found", "That purchase order doesn't exist.");

    private static readonly Error ChangedElsewhere = new("po.changed", "Someone else changed this purchase order while you were working on it. Reload it to see their changes, then make yours again.");
}
