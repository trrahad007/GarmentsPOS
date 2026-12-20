using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Notifications;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Purchasing;

/// <summary>
/// Purchase orders: draft, edit and submit (PUR-01); approve, reject, cancel and short-close (PUR-02). Orders never
/// touch stock (rule R3: this service has no dependency on StockService). Totals are always recomputed here.
/// Endpoint permissions (purchasing.po.view / create / approve / cancel) are enforced by the controller; every
/// decision is also guarded by status and the order's version, so two managers can't decide the same order twice.
/// </summary>
public sealed class PurchaseOrderService(
    IApplicationDbContext db,
    IDocumentNumberGenerator numbers,
    IBusinessCalendar calendar,
    IClock clock,
    ICurrentUser currentUser,
    IUserNames userNames,
    NotificationService notifications,
    AppSettings settings)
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

        var (from, to) = DateFilter.Ordered(query.From, query.To);
        if (from is { } fromDate)
        {
            orders = orders.Where(p => p.OrderDate >= fromDate);
        }

        if (to is { } toDate)
        {
            orders = orders.Where(p => p.OrderDate <= toDate);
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
                p.ApprovedById, p.ApprovedAt, p.RejectedById, p.RejectedAt, p.CancelledById, p.CancelledAt, p.CancellationReason,
                p.ClosedById, p.ClosedAt, p.CloseReason, p.SupplierRespondedById, p.SupplierRespondedAt,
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

        var userIds = new[] { order.CreatedById, order.SubmittedById, order.ApprovedById, order.RejectedById, order.CancelledById, order.ClosedById, order.SupplierRespondedById }
            .OfType<string>().ToList();
        var names = await userNames.GetAsync(userIds, cancellationToken).ConfigureAwait(false);
        string? Name(string? userId) => userId is null ? null : names.GetValueOrDefault(userId);

        var history = new List<OrderEvent>();
        if (order.ApprovedAt is { } approvedAt)
        {
            history.Add(new OrderEvent("Approved", calendar.ToLocalTime(approvedAt), Name(order.ApprovedById), order.Status == PurchaseOrderStatus.Rejected ? null : order.ApprovalNote));
        }

        if (order.RejectedAt is { } rejectedAt)
        {
            history.Add(new OrderEvent("Rejected", calendar.ToLocalTime(rejectedAt), Name(order.RejectedById), order.ApprovalNote));
        }

        if (order.SupplierRespondedAt is { } respondedAt)
        {
            var declined = order.SupplierRejectionReason is not null;
            history.Add(new OrderEvent(declined ? "Declined by supplier" : "Confirmed by supplier", calendar.ToLocalTime(respondedAt),
                Name(order.SupplierRespondedById) is { } who ? $"{who} ({order.SupplierName})" : order.SupplierName, order.SupplierRejectionReason));
        }

        if (order.CancelledAt is { } cancelledAt)
        {
            history.Add(new OrderEvent("Cancelled", calendar.ToLocalTime(cancelledAt), Name(order.CancelledById), order.CancellationReason));
        }

        if (order.ClosedAt is { } closedAt)
        {
            history.Add(new OrderEvent("Closed short", calendar.ToLocalTime(closedAt), Name(order.ClosedById), order.CloseReason));
        }

        return new PurchaseOrderDetails(
            order.Id, order.PoNumber, order.SupplierId, order.SupplierName, order.SupplierCode, order.SupplierPhone, order.SupplierActive,
            order.WarehouseId, order.WarehouseName, order.OrderDate, order.ExpectedDeliveryDate, order.Status, order.Subtotal, order.TotalAmount,
            order.Notes, Name(order.CreatedById), calendar.ToLocalTime(order.CreatedAt), Name(order.SubmittedById),
            order.SubmittedAt is { } submitted ? calendar.ToLocalTime(submitted) : null,
            order.ApprovalNote, order.SupplierRejectionReason, order.Version,
            lines.Select(l => new OrderLineView(l.Id, l.VariantId, l.ProductId, l.ProductName, l.Sku, l.ColorName, l.SizeName,
                l.QuantityOrdered, l.UnitCost, PurchaseOrderLine.LineTotal(l.QuantityOrdered, l.UnitCost), l.QuantityReceived, l.QuantityAccepted)).ToList())
        {
            History = history.OrderBy(h => h.AtLocal).ToList(),
            RaisedByUserIds = new[] { order.CreatedById, order.SubmittedById }.OfType<string>().Distinct().ToList(),
        };
    }

    /// <summary>Whether the setting that stops people approving their own orders is on.</summary>
    public Task<bool> IsSelfApprovalBlockedAsync(CancellationToken cancellationToken = default) =>
        settings.GetBoolAsync(AppSettings.BlockPurchaseOrderSelfApproval, defaultValue: false, cancellationToken);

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
        // A resubmitted order starts a fresh review; the earlier decision stays in the audit log.
        (order.RejectedById, order.RejectedAt, order.ApprovalNote) = (null, null, null);

        await notifications.QueueForRoleAsync(Roles.Manager, new NotificationMessage(
            $"{order.PoNumber} needs approval",
            $"{await SupplierNameAsync(order.SupplierId, cancellationToken).ConfigureAwait(false)} · ৳{order.TotalAmount.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)} · {order.Lines.Count} item{(order.Lines.Count == 1 ? "" : "s")}",
            Link(order.Id)), cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>PendingApproval → Approved. The supplier can see the order from now on.</summary>
    public async Task<Result> ApproveAsync(int id, Guid version, string? note, CancellationToken cancellationToken = default)
    {
        var (order, error) = await LoadForDecisionAsync(id, version, PurchaseOrderStatus.PendingApproval, "approved", cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return Result.Fail(error);
        }

        if (Clean(note) is { Length: > PurchaseOrder.ReasonLength })
        {
            return Result.Fail("po.note", $"Use {PurchaseOrder.ReasonLength} characters or fewer for the note.");
        }

        if (await IsSelfApprovalBlockedAsync(cancellationToken).ConfigureAwait(false)
            && currentUser.UserId is { } me && (order!.CreatedById == me || order.SubmittedById == me))
        {
            return Result.Fail("po.self_approval", "You raised this order, so another manager has to approve it.");
        }

        var supplier = await db.Suppliers.Where(s => s.Id == order!.SupplierId).Select(s => new { s.SupplierName, s.IsActive })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (supplier is not { IsActive: true })
        {
            return Result.Fail("po.supplier", "The supplier is no longer active, so the order can't be approved. Reject or cancel it instead.");
        }

        order!.Status = PurchaseOrderStatus.Approved;
        order.ApprovedById = currentUser.UserId;
        order.ApprovedAt = clock.UtcNow;
        order.ApprovalNote = Clean(note);

        notifications.QueueForUser(order.CreatedById, new NotificationMessage(
            $"{order.PoNumber} approved", $"Your purchase order to {supplier.SupplierName} was approved and is now visible to the supplier.", Link(order.Id), NotificationSeverity.Success));
        await notifications.QueueForSupplierAsync(order.SupplierId, new NotificationMessage(
            $"New purchase order {order.PoNumber}", $"{order.Lines.Count} item{(order.Lines.Count == 1 ? "" : "s")}, ৳{order.TotalAmount.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}. Please confirm or decline it.", SupplierLink(order.Id)),
            cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>PendingApproval → Rejected, with a reason for the creator, who can edit and resubmit it.</summary>
    public async Task<Result> RejectAsync(int id, Guid version, string? reason, CancellationToken cancellationToken = default)
    {
        if (ReasonError(reason, "rejecting") is { } reasonError)
        {
            return Result.Fail(reasonError);
        }

        var (order, error) = await LoadForDecisionAsync(id, version, PurchaseOrderStatus.PendingApproval, "rejected", cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return Result.Fail(error);
        }

        order!.Status = PurchaseOrderStatus.Rejected;
        order.RejectedById = currentUser.UserId;
        order.RejectedAt = clock.UtcNow;
        order.ApprovalNote = Clean(reason);

        notifications.QueueForUser(order.CreatedById, new NotificationMessage(
            $"{order.PoNumber} rejected", $"Reason: {order.ApprovalNote}. Edit the order and submit it again.", Link(order.Id), NotificationSeverity.Warning));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>Cancels an open order on which nothing has been received. The supplier is told if it had seen the order.</summary>
    public async Task<Result> CancelAsync(int id, Guid version, string? reason, CancellationToken cancellationToken = default)
    {
        if (ReasonError(reason, "cancelling") is { } reasonError)
        {
            return Result.Fail(reasonError);
        }

        var order = await db.PurchaseOrders.Include(p => p.Lines).SingleOrDefaultAsync(p => p.Id == id, cancellationToken).ConfigureAwait(false);
        if (order is null)
        {
            return Result.Fail(NotFound);
        }

        if (order.Version != version)
        {
            return Result.Fail(ChangedElsewhere);
        }

        if (order.Lines.Any(l => l.QuantityReceived > 0))
        {
            return Result.Fail("po.has_receipts", $"Goods have already been received on {order.PoNumber}, so it can't be cancelled. Close it short instead.");
        }

        if (!PurchaseOrderStatuses.IsCancellable(order.Status))
        {
            return Result.Fail("po.not_cancellable", $"{order.PoNumber} is {Describe(order.Status)} and can't be cancelled.");
        }

        var supplierSawIt = PurchaseOrderStatuses.IsVisibleToSupplier(order.Status);
        order.Status = PurchaseOrderStatus.Cancelled;
        order.CancelledById = currentUser.UserId;
        order.CancelledAt = clock.UtcNow;
        order.CancellationReason = Clean(reason);

        notifications.QueueForUser(order.CreatedById, new NotificationMessage(
            $"{order.PoNumber} cancelled", $"Reason: {order.CancellationReason}", Link(order.Id), NotificationSeverity.Warning));
        if (supplierSawIt)
        {
            await notifications.QueueForSupplierAsync(order.SupplierId, new NotificationMessage(
                $"Purchase order {order.PoNumber} cancelled", $"Please don't send these goods. Reason: {order.CancellationReason}", SupplierLink(order.Id), NotificationSeverity.Warning),
                cancellationToken).ConfigureAwait(false);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>Closes a partly received order: the remaining quantities won't be delivered. Nothing about stock changes.</summary>
    public async Task<Result> ShortCloseAsync(int id, Guid version, string? reason, CancellationToken cancellationToken = default)
    {
        if (ReasonError(reason, "closing") is { } reasonError)
        {
            return Result.Fail(reasonError);
        }

        var (order, error) = await LoadForDecisionAsync(id, version, PurchaseOrderStatus.PartiallyReceived, "closed short", cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return Result.Fail(error);
        }

        order!.Status = PurchaseOrderStatus.Closed;
        order.ClosedById = currentUser.UserId;
        order.ClosedAt = clock.UtcNow;
        order.CloseReason = Clean(reason);

        notifications.QueueForUser(order.CreatedById, new NotificationMessage(
            $"{order.PoNumber} closed short", $"The rest won't be delivered. Reason: {order.CloseReason}", Link(order.Id)));
        await notifications.QueueForSupplierAsync(order.SupplierId, new NotificationMessage(
            $"Purchase order {order.PoNumber} closed", $"The outstanding quantities are no longer needed. Reason: {order.CloseReason}", SupplierLink(order.Id)), cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    private async Task<(PurchaseOrder? Order, Error? Error)> LoadForDecisionAsync(
        int id, Guid version, PurchaseOrderStatus required, string verb, CancellationToken cancellationToken)
    {
        var order = await db.PurchaseOrders.Include(p => p.Lines).SingleOrDefaultAsync(p => p.Id == id, cancellationToken).ConfigureAwait(false);
        if (order is null)
        {
            return (null, NotFound);
        }

        if (order.Status != required)
        {
            return (null, new Error("po.wrong_status", $"{order.PoNumber} is {Describe(order.Status)}, so it can't be {verb}. Someone may have dealt with it already."));
        }

        return order.Version != version ? (null, ChangedElsewhere) : (order, null);
    }

    private static Error? ReasonError(string? reason, string action) =>
        Clean(reason) switch
        {
            null => new Error("po.reason", $"Give a reason for {action} the order."),
            { Length: > PurchaseOrder.ReasonLength } => new Error("po.reason", $"Use {PurchaseOrder.ReasonLength} characters or fewer for the reason."),
            _ => null,
        };

    private async Task<string> SupplierNameAsync(int supplierId, CancellationToken cancellationToken) =>
        await db.Suppliers.IgnoreQueryFilters().Where(s => s.Id == supplierId).Select(s => s.SupplierName)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? "Supplier";

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Link(int id) => $"/Purchasing/Orders/{id}";

    /// <summary>The supplier portal's page for the order (SUP-01).</summary>
    private static string SupplierLink(int id) => $"/Supplier/Orders/{id}";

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
