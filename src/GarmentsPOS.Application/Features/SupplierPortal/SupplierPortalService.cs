using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.SupplierPortal;

/// <summary>
/// The supplier portal's read side (SUP-01; docs/BUSINESS_WORKFLOWS.md §7). Every query starts from
/// <see cref="Visible"/>: orders of the signed-in user's supplier (from the claim, never from the request) that have
/// been approved at some point. Drafts, orders awaiting approval, rejected orders and orders cancelled before
/// approval never reach the supplier; anything else is "not found".
/// </summary>
public sealed class SupplierPortalService(IApplicationDbContext db, ICurrentUser currentUser, IBusinessCalendar calendar)
{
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
                PurchaseOrderLine.LineTotal(l.QuantityOrdered, l.UnitCost), l.QuantityReceived)).ToList());
    }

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
