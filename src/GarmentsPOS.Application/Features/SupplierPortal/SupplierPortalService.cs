using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.Notifications;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.SupplierPortal;

/// <summary>
/// The supplier portal's read side (SUP-01; docs/BUSINESS_WORKFLOWS.md §7). Every query starts from
/// <see cref="Visible"/>: orders of the signed-in user's supplier (from the claim, never from the request) that have
/// been approved at some point. Drafts, orders awaiting approval, rejected orders and orders cancelled before
/// approval never reach the supplier; anything else is "not found". The supplier's answer to a newly approved order
/// (confirm or decline, SUP-02) goes through the same filter.
/// </summary>
public sealed class SupplierPortalService(
    IApplicationDbContext db, ICurrentUser currentUser, IBusinessCalendar calendar, IClock clock, NotificationService notifications)
{
    public const int ReasonLength = PurchaseOrder.ReasonLength;

    private static readonly Error NotFound = new("supplierportal.not_found", "That purchase order doesn't exist.");
    private static readonly Error ChangedElsewhere = new("supplierportal.changed",
        "The shop changed this order while you were looking at it. Check the latest version below and answer again.");
    private static readonly string[] StaffToTell = [Roles.Manager, Roles.InventoryOfficer];

    private static readonly PurchaseOrderStatus[] OpenStatuses =
        [PurchaseOrderStatus.Approved, PurchaseOrderStatus.SupplierConfirmed, PurchaseOrderStatus.PartiallyReceived];

    public async Task<SupplierPortalSummary> SummaryAsync(CancellationToken cancellationToken = default)
    {
        var open = await Visible().Where(p => OpenStatuses.Contains(p.Status))
            .Select(p => new
            {
                p.Status,
                p.TotalAmount,
                ToDeliver = p.Lines.Sum(l => l.QuantityOrdered - l.QuantityReceived),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var recent = await ListAsync(new SupplierOrderQuery(PageSize: 5), cancellationToken).ConfigureAwait(false);
        return new SupplierPortalSummary(
            open.Count(o => o.Status == PurchaseOrderStatus.Approved),
            open.Count,
            open.Sum(o => o.TotalAmount),
            open.Sum(o => o.ToDeliver),
            recent.Items);
    }

    public async Task<PagedResult<SupplierOrderRow>> ListAsync(SupplierOrderQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var orders = Visible();
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            orders = orders.Where(p => p.PoNumber.Contains(search));
        }

        if (query.Stage is { } stage)
        {
            var statuses = SupplierOrderStages.Statuses(stage);
            orders = orders.Where(p => statuses.Contains(p.Status));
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

        var page = await orders
            .OrderByDescending(p => p.ApprovedAt).ThenByDescending(p => p.Id)
            .Select(p => new
            {
                p.Id, p.PoNumber, p.OrderDate, p.ExpectedDeliveryDate, DeliverTo = p.Warehouse!.Name, p.Status, p.TotalAmount,
                Units = p.Lines.Sum(l => l.QuantityOrdered), Received = p.Lines.Sum(l => l.QuantityReceived),
            })
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);

        return new PagedResult<SupplierOrderRow>(
            page.Items.Select(p => new SupplierOrderRow(p.Id, p.PoNumber, p.OrderDate, p.ExpectedDeliveryDate, p.DeliverTo,
                SupplierOrderStages.From(p.Status), p.Units, p.Received, p.TotalAmount)).ToList(),
            page.Page, page.PageSize, page.TotalCount);
    }

    /// <summary>One of the supplier's own visible orders; null (shown as 404) for anything else.</summary>
    public async Task<SupplierOrderDetails?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var order = await Visible().Where(p => p.Id == id)
            .Select(p => new
            {
                p.Id, p.PoNumber, p.OrderDate, p.ExpectedDeliveryDate, DeliverTo = p.Warehouse!.Name, p.Warehouse.Location,
                p.Status, p.TotalAmount, p.ApprovedAt, p.CancellationReason, p.CloseReason,
                p.SupplierRespondedAt, p.SupplierRejectionReason, p.Version,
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
                Sku = l.Variant == null ? "—" : l.Variant.Sku,
                Barcode = l.Variant == null ? null : l.Variant.Barcode,
                ProductName = l.Variant == null ? "Item" : l.Variant.Product!.Name,
                ColorName = l.Variant == null ? "" : l.Variant.Color!.Name,
                SizeName = l.Variant == null ? "" : l.Variant.Size!.Name,
                l.QuantityOrdered, l.UnitCost, l.QuantityReceived,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return new SupplierOrderDetails(
            order.Id, order.PoNumber, order.OrderDate, order.ExpectedDeliveryDate, order.DeliverTo, order.Location,
            SupplierOrderStages.From(order.Status), order.TotalAmount,
            order.ApprovedAt is { } approved ? calendar.ToLocalTime(approved) : null,
            order.Status == PurchaseOrderStatus.Cancelled ? order.CancellationReason : null,
            order.Status == PurchaseOrderStatus.Closed ? order.CloseReason : null,
            lines.Select(l => new SupplierOrderLine(l.Sku, l.Barcode, l.ProductName, l.ColorName, l.SizeName, l.QuantityOrdered, l.UnitCost,
                PurchaseOrderLine.LineTotal(l.QuantityOrdered, l.UnitCost), l.QuantityReceived)).ToList())
        {
            RespondedAtLocal = order.SupplierRespondedAt is { } responded ? calendar.ToLocalTime(responded) : null,
            DeclineReason = order.SupplierRejectionReason,
            Version = order.Version,
        };
    }

    /// <summary>Approved → SupplierConfirmed: the supplier agrees to deliver the order as it stands.</summary>
    public async Task<Result> ConfirmAsync(int id, Guid version, CancellationToken cancellationToken = default)
    {
        var (order, supplierName, error) = await LoadForResponseAsync(id, version, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return Result.Fail(error);
        }

        order!.Status = PurchaseOrderStatus.SupplierConfirmed;
        order.SupplierRespondedAt = clock.UtcNow;
        order.SupplierRespondedById = currentUser.UserId;
        order.SupplierRejectionReason = null;

        await notifications.QueueForRolesAndUsersAsync(StaffToTell, [order.CreatedById], new NotificationMessage(
            $"{order.PoNumber} confirmed by supplier", $"{supplierName} confirmed the order and will deliver it.", StaffLink(order.Id), NotificationSeverity.Success),
            cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>Approved → SupplierRejected, with the supplier's reason. The shop then cancels or re-orders.</summary>
    public async Task<Result> DeclineAsync(int id, Guid version, string? reason, CancellationToken cancellationToken = default)
    {
        var cleaned = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (cleaned is null)
        {
            return Result.Fail("supplierportal.reason", "Tell the shop why you're declining, for example \"Fabric out of stock until March\".");
        }

        if (cleaned.Length > ReasonLength)
        {
            return Result.Fail("supplierportal.reason", $"Use {ReasonLength} characters or fewer for the reason.");
        }

        var (order, supplierName, error) = await LoadForResponseAsync(id, version, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return Result.Fail(error);
        }

        order!.Status = PurchaseOrderStatus.SupplierRejected;
        order.SupplierRespondedAt = clock.UtcNow;
        order.SupplierRespondedById = currentUser.UserId;
        order.SupplierRejectionReason = cleaned;

        await notifications.QueueForRolesAndUsersAsync(StaffToTell, [order.CreatedById], new NotificationMessage(
            $"{order.PoNumber} declined by supplier", $"{supplierName}: {cleaned}. Cancel the order or raise a new one.", StaffLink(order.Id), NotificationSeverity.Warning),
            cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <summary>
    /// Loads one of the signed-in supplier's visible orders for an answer (tracked). Another supplier's order, or one
    /// never approved, is "not found"; an order that is no longer waiting for an answer, or a stale version, is refused.
    /// </summary>
    private async Task<(PurchaseOrder? Order, string SupplierName, Error? Error)> LoadForResponseAsync(int id, Guid version, CancellationToken cancellationToken)
    {
        if (currentUser.SupplierId is not { } supplierId)
        {
            return (null, "", NotFound);
        }

        var order = await db.PurchaseOrders
            .SingleOrDefaultAsync(p => p.Id == id && p.SupplierId == supplierId && p.ApprovedAt != null, cancellationToken).ConfigureAwait(false);
        if (order is null)
        {
            return (null, "", NotFound);
        }

        if (order.Status != PurchaseOrderStatus.Approved)
        {
            var stage = SupplierOrderStages.From(order.Status);
            var message = stage switch
            {
                SupplierOrderStage.Confirmed => $"You've already confirmed {order.PoNumber}.",
                SupplierOrderStage.Declined => $"You've already declined {order.PoNumber}.",
                SupplierOrderStage.Cancelled => $"The shop cancelled {order.PoNumber}, so there's nothing to answer.",
                _ => $"{order.PoNumber} is no longer waiting for your answer.",
            };
            return (null, "", new Error("supplierportal.not_awaiting", message));
        }

        if (order.Version != version)
        {
            return (null, "", ChangedElsewhere);
        }

        var supplier = await db.Suppliers.AsNoTracking().Where(s => s.Id == supplierId).Select(s => new { s.SupplierName, s.IsActive })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (supplier is not { IsActive: true })
        {
            return (null, "", NotFound);
        }

        return (order, supplier.SupplierName, null);
    }

    private static string StaffLink(int orderId) => $"/Purchasing/Orders/{orderId}";

    /// <summary>The signed-in supplier's orders that have been approved at some point. Empty for anyone without a supplier.</summary>
    private IQueryable<PurchaseOrder> Visible()
    {
        if (currentUser.SupplierId is not { } supplierId)
        {
            return db.PurchaseOrders.AsNoTracking().Where(_ => false);
        }

        return db.PurchaseOrders.AsNoTracking().Where(p => p.SupplierId == supplierId && p.ApprovedAt != null);
    }
}
