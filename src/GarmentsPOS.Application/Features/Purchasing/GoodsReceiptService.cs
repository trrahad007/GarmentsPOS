using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Features.Notifications;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Purchasing;

/// <summary>
/// Goods receiving with inspection (PUR-04; docs/BUSINESS_WORKFLOWS.md §1 steps 6–7). Posting a receipt is one
/// transaction: it numbers the GRN, puts the accepted quantities into the order's warehouse through
/// <see cref="StockService"/> at the order's unit cost (updating the weighted average cost), records rejected
/// quantities as <see cref="Rejection"/>s (never stock), and moves the order to partly received or received.
/// Quantities and money are always recomputed here from the order; the form only says how many were accepted and
/// rejected per line.
/// </summary>
public sealed class GoodsReceiptService(
    IApplicationDbContext db,
    StockService stock,
    IDocumentNumberGenerator numbers,
    IBusinessCalendar calendar,
    IClock clock,
    ICurrentUser currentUser,
    IUserNames userNames,
    NotificationService notifications)
{
    private static readonly Error NotFound = new("grn.not_found", "That purchase order doesn't exist.");
    private static readonly Error ChangedElsewhere = new("grn.changed",
        "Someone else changed or received this order while you were working. Check the quantities still to receive and enter the delivery again.");

    public async Task<IReadOnlyList<RejectionReasonOption>> ActiveReasonsAsync(CancellationToken cancellationToken = default) =>
        await db.RejectionReasons.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new RejectionReasonOption(r.Id, r.Name)).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>The order and its lines for the receiving form; null if the order doesn't exist.</summary>
    public async Task<ReceivingForm?> GetFormAsync(int purchaseOrderId, CancellationToken cancellationToken = default)
    {
        var order = await db.PurchaseOrders.AsNoTracking().Where(p => p.Id == purchaseOrderId)
            .Select(p => new
            {
                p.Id, p.PoNumber, p.Status, p.Version,
                SupplierName = p.Supplier == null ? "Removed supplier" : p.Supplier.SupplierName,
                WarehouseName = p.Warehouse!.Name,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (order is null)
        {
            return null;
        }

        var lines = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.PurchaseOrderId == purchaseOrderId)
            .OrderBy(l => l.Variant!.Product!.Name).ThenBy(l => l.Variant!.Color!.Name).ThenBy(l => l.Variant!.Size!.SortOrder)
            .Select(l => new ReceivableLine(
                l.Id, l.VariantId,
                l.Variant == null ? "—" : l.Variant.Sku,
                l.Variant == null ? "Removed item" : l.Variant.Product!.Name,
                l.Variant == null ? "" : l.Variant.Color!.Name,
                l.Variant == null ? "" : l.Variant.Size!.Name,
                l.Variant == null ? null : l.Variant.Barcode,
                l.QuantityOrdered, l.QuantityReceived, l.UnitCost))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return new ReceivingForm(order.Id, order.PoNumber, order.Status, order.SupplierName, order.WarehouseName, order.Version,
            lines, await ActiveReasonsAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Records and posts a delivery against the order. Returns the new receipt's id.</summary>
    public async Task<Result<int>> PostAsync(int purchaseOrderId, GoodsReceiptInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var order = await db.PurchaseOrders.Include(p => p.Lines)
            .SingleOrDefaultAsync(p => p.Id == purchaseOrderId, cancellationToken).ConfigureAwait(false);
        if (order is null)
        {
            return Result<int>.Fail(NotFound);
        }

        if (!PurchaseOrderStatuses.IsReceivable(order.Status))
        {
            return Fail("grn.not_receivable", order.Status switch
            {
                PurchaseOrderStatus.Draft or PurchaseOrderStatus.PendingApproval or PurchaseOrderStatus.Rejected =>
                    $"{order.PoNumber} hasn't been approved yet, so nothing can be received against it.",
                PurchaseOrderStatus.SupplierRejected => $"The supplier declined {order.PoNumber}. Cancel it and raise a new order for these goods.",
                PurchaseOrderStatus.Received => $"Everything on {order.PoNumber} has already been received.",
                _ => $"{order.PoNumber} is {order.Status.ToString().ToLowerInvariant()}, so nothing more can be received against it.",
            });
        }

        if (order.Version != input.Version)
        {
            return Result<int>.Fail(ChangedElsewhere);
        }

        var entered = input.Lines.Where(l => l.Accepted != 0 || l.Rejected != 0).ToList();
        if (entered.Count == 0)
        {
            return Fail("grn.empty", "Enter the accepted or rejected quantity for at least one item.");
        }

        if (entered.GroupBy(l => l.PurchaseOrderLineId).Any(g => g.Count() > 1))
        {
            return Fail("grn.line", "An item appears twice. Reload the page and enter the delivery again.");
        }

        var orderLines = order.Lines.ToDictionary(l => l.Id);
        if (entered.Any(l => !orderLines.ContainsKey(l.PurchaseOrderLineId)))
        {
            return Fail("grn.line", "Some items aren't on this order. Reload the page and enter the delivery again.");
        }

        var variantIds = entered.Select(l => orderLines[l.PurchaseOrderLineId].VariantId).ToList();
        var skus = await db.ProductVariants.IgnoreQueryFilters().AsNoTracking().Where(v => variantIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.Sku, cancellationToken).ConfigureAwait(false);
        var reasonIds = await db.RejectionReasons.AsNoTracking().Where(r => r.IsActive).Select(r => r.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        foreach (var line in entered)
        {
            var orderLine = orderLines[line.PurchaseOrderLineId];
            var sku = skus.GetValueOrDefault(orderLine.VariantId, "An item");
            if (line.Accepted < 0 || line.Rejected < 0)
            {
                return Fail("grn.quantity", $"{sku}: quantities can't be negative.");
            }

            var outstanding = orderLine.QuantityOrdered - orderLine.QuantityReceived;
            if (line.Accepted + line.Rejected > outstanding)
            {
                return Fail("grn.over_delivery", outstanding == 0
                    ? $"{sku} has already been received in full. Goods beyond the order need a new purchase order."
                    : $"{sku}: only {outstanding} still to receive, but {line.Accepted + line.Rejected} were entered. Goods beyond the order need a new purchase order.");
            }

            if (line.Rejected > 0 && (line.RejectionReasonId is not { } reasonId || !reasonIds.Contains(reasonId)))
            {
                return Fail("grn.reason", $"{sku}: choose why {line.Rejected} {(line.Rejected == 1 ? "was" : "were")} rejected.");
            }

            if (Clean(line.Notes) is { Length: > GoodsReceiptLine.NotesLength })
            {
                return Fail("grn.notes", $"{sku}: use {GoodsReceiptLine.NotesLength} characters or fewer for the inspection notes.");
            }
        }

        var invoice = Clean(input.SupplierInvoiceNumber);
        if (invoice is { Length: > GoodsReceipt.InvoiceNumberLength })
        {
            return Fail("grn.invoice", $"Use {GoodsReceipt.InvoiceNumberLength} characters or fewer for the invoice number.");
        }

        if (invoice is not null && await db.GoodsReceipts.AnyAsync(g => g.SupplierId == order.SupplierId && g.SupplierInvoiceNumber == invoice, cancellationToken).ConfigureAwait(false))
        {
            return Fail("grn.invoice", $"Invoice {invoice} from this supplier has already been received. Check the number on the supplier's paperwork.");
        }

        var notes = Clean(input.Notes);
        if (notes is { Length: > GoodsReceipt.NotesLength })
        {
            return Fail("grn.notes", $"Use {GoodsReceipt.NotesLength} characters or fewer for the notes.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var receipt = new GoodsReceipt
        {
            GrnNumber = await numbers.NextAsync(DocumentType.GoodsReceipt, cancellationToken).ConfigureAwait(false),
            PurchaseOrderId = order.Id,
            SupplierId = order.SupplierId,
            WarehouseId = order.WarehouseId,
            SupplierInvoiceNumber = invoice,
            ReceivedAt = clock.UtcNow,
            ReceivedOn = calendar.Today,
            ReceivedById = currentUser.UserId,
            Notes = notes,
        };

        // Lines in variant order, like every stock write, so concurrent postings lock rows in the same order.
        foreach (var line in entered.OrderBy(l => orderLines[l.PurchaseOrderLineId].VariantId))
        {
            var orderLine = orderLines[line.PurchaseOrderLineId];
            receipt.Lines.Add(new GoodsReceiptLine
            {
                PurchaseOrderLineId = orderLine.Id,
                VariantId = orderLine.VariantId,
                QuantityReceived = line.Accepted + line.Rejected,
                QuantityAccepted = line.Accepted,
                QuantityRejected = line.Rejected,
                RejectionReasonId = line.Rejected > 0 ? line.RejectionReasonId : null,
                UnitCost = orderLine.UnitCost,
                InspectionNotes = Clean(line.Notes),
            });
            orderLine.QuantityReceived += line.Accepted + line.Rejected;
            orderLine.QuantityAccepted += line.Accepted;
        }

        receipt.AcceptedTotal = receipt.Lines.Sum(l => PurchaseOrderLine.LineTotal(l.QuantityAccepted, l.UnitCost));
        order.Status = order.Lines.All(l => l.QuantityReceived == l.QuantityOrdered) ? PurchaseOrderStatus.Received : PurchaseOrderStatus.PartiallyReceived;
        db.GoodsReceipts.Add(receipt);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var accepted = receipt.Lines.Where(l => l.QuantityAccepted > 0).ToList();
        var acceptedIds = accepted.Select(l => l.VariantId).ToList();
        var onHand = await db.StockBalances.Where(b => acceptedIds.Contains(b.VariantId))
            .GroupBy(b => b.VariantId).Select(g => new { VariantId = g.Key, Total = g.Sum(b => b.QuantityOnHand) })
            .ToDictionaryAsync(x => x.VariantId, x => x.Total, cancellationToken).ConfigureAwait(false);
        var variants = await db.ProductVariants.IgnoreQueryFilters().Where(v => acceptedIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, cancellationToken).ConfigureAwait(false);
        foreach (var line in accepted)
        {
            var variant = variants[line.VariantId];
            variant.AverageCost = AverageCost.Blend(onHand.GetValueOrDefault(line.VariantId), variant.AverageCost, line.QuantityAccepted, line.UnitCost);
            var moved = await stock.IncreaseAsync(
                new StockMovement(line.VariantId, receipt.WarehouseId, line.QuantityAccepted, StockTransactionType.GoodsReceipt, StockSourceType.GoodsReceipt,
                    receipt.Id, line.Id, line.UnitCost, receipt.GrnNumber),
                cancellationToken).ConfigureAwait(false);
            if (moved.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return Result<int>.Fail(moved.Errors[0]);
            }
        }

        var rejected = receipt.Lines.Where(l => l.QuantityRejected > 0).ToList();
        foreach (var line in rejected)
        {
            db.Rejections.Add(new Rejection
            {
                VariantId = line.VariantId,
                WarehouseId = receipt.WarehouseId,
                SourceType = RejectionSource.GoodsReceipt,
                SourceId = receipt.Id,
                SourceLineId = line.Id,
                Quantity = line.QuantityRejected,
                RejectionReasonId = line.RejectionReasonId!.Value,
                Notes = line.InspectionNotes,
                RejectedAt = receipt.ReceivedAt,
            });
        }

        if (rejected.Count > 0)
        {
            var supplier = await db.Suppliers.IgnoreQueryFilters().AsNoTracking().Where(s => s.Id == order.SupplierId)
                .Select(s => s.SupplierName).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? "the supplier";
            var units = rejected.Sum(l => l.QuantityRejected);
            await notifications.QueueForRoleAsync(Roles.Manager, new NotificationMessage(
                $"{receipt.GrnNumber}: {units} unit{(units == 1 ? "" : "s")} rejected",
                $"From {supplier} on {order.PoNumber}. The rejected goods are held apart from stock until they're returned or written off.",
                $"/Purchasing/Receipts/{receipt.Id}", NotificationSeverity.Warning), cancellationToken).ConfigureAwait(false);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result<int>.Success(receipt.Id);
    }

    public async Task<PagedResult<GoodsReceiptRow>> ListAsync(GoodsReceiptQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var receipts = db.GoodsReceipts.AsNoTracking();
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            receipts = receipts.Where(g => g.GrnNumber.Contains(search) || g.PurchaseOrder!.PoNumber.Contains(search)
                || (g.SupplierInvoiceNumber != null && g.SupplierInvoiceNumber.Contains(search))
                || (g.Supplier != null && g.Supplier.SupplierName.Contains(search)));
        }

        if (query.SupplierId is { } supplierId)
        {
            receipts = receipts.Where(g => g.SupplierId == supplierId);
        }

        var (from, to) = DateFilter.Ordered(query.From, query.To);
        if (from is { } fromDate)
        {
            var startUtc = calendar.ToUtcRange(new DateRange(fromDate, fromDate)).StartUtc;
            receipts = receipts.Where(g => g.ReceivedAt >= startUtc);
        }

        if (to is { } toDate)
        {
            var endUtc = calendar.ToUtcRange(new DateRange(toDate, toDate)).EndUtcExclusive;
            receipts = receipts.Where(g => g.ReceivedAt < endUtc);
        }

        var page = await receipts.OrderByDescending(g => g.ReceivedAt).ThenByDescending(g => g.Id)
            .Select(g => new
            {
                g.Id, g.GrnNumber, g.ReceivedAt, g.PurchaseOrderId, g.PurchaseOrder!.PoNumber,
                SupplierName = g.Supplier == null ? "Removed supplier" : g.Supplier.SupplierName,
                WarehouseName = g.Warehouse!.Name, g.SupplierInvoiceNumber, g.AcceptedTotal,
                Accepted = g.Lines.Sum(l => l.QuantityAccepted), Rejected = g.Lines.Sum(l => l.QuantityRejected),
            })
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);
        return new PagedResult<GoodsReceiptRow>(
            page.Items.Select(g => new GoodsReceiptRow(g.Id, g.GrnNumber, calendar.ToLocalTime(g.ReceivedAt), g.PurchaseOrderId, g.PoNumber, g.SupplierName,
                g.WarehouseName, g.SupplierInvoiceNumber, g.Accepted, g.Rejected, g.AcceptedTotal)).ToList(),
            page.Page, page.PageSize, page.TotalCount);
    }

    /// <summary>Receipts posted against one order, oldest first.</summary>
    public async Task<IReadOnlyList<GoodsReceiptRow>> ForOrderAsync(int purchaseOrderId, CancellationToken cancellationToken = default)
    {
        var rows = await db.GoodsReceipts.AsNoTracking().Where(g => g.PurchaseOrderId == purchaseOrderId)
            .OrderBy(g => g.ReceivedAt).ThenBy(g => g.Id)
            .Select(g => new
            {
                g.Id, g.GrnNumber, g.ReceivedAt, g.PurchaseOrderId, g.PurchaseOrder!.PoNumber,
                SupplierName = g.Supplier == null ? "Removed supplier" : g.Supplier.SupplierName,
                WarehouseName = g.Warehouse!.Name, g.SupplierInvoiceNumber, g.AcceptedTotal,
                Accepted = g.Lines.Sum(l => l.QuantityAccepted), Rejected = g.Lines.Sum(l => l.QuantityRejected),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(g => new GoodsReceiptRow(g.Id, g.GrnNumber, calendar.ToLocalTime(g.ReceivedAt), g.PurchaseOrderId, g.PoNumber, g.SupplierName,
            g.WarehouseName, g.SupplierInvoiceNumber, g.Accepted, g.Rejected, g.AcceptedTotal)).ToList();
    }

    public async Task<GoodsReceiptDetails?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var receipt = await db.GoodsReceipts.AsNoTracking().Where(g => g.Id == id)
            .Select(g => new
            {
                g.Id, g.GrnNumber, g.PurchaseOrderId, g.PurchaseOrder!.PoNumber,
                SupplierName = g.Supplier == null ? "Removed supplier" : g.Supplier.SupplierName,
                SupplierCode = g.Supplier == null ? "—" : g.Supplier.SupplierCode,
                WarehouseName = g.Warehouse!.Name, g.SupplierInvoiceNumber, g.ReceivedAt, g.ReceivedById, g.Notes, g.AcceptedTotal, g.PaidAmount, g.SupplierId, g.ReturnedAmount,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (receipt is null)
        {
            return null;
        }

        var lines = await db.GoodsReceiptLines.AsNoTracking().Where(l => l.GoodsReceiptId == id)
            .OrderBy(l => l.Variant!.Product!.Name).ThenBy(l => l.Variant!.Color!.Name).ThenBy(l => l.Variant!.Size!.SortOrder)
            .Select(l => new
            {
                Sku = l.Variant == null ? "—" : l.Variant.Sku,
                ProductName = l.Variant == null ? "Removed item" : l.Variant.Product!.Name,
                ColorName = l.Variant == null ? "" : l.Variant.Color!.Name,
                SizeName = l.Variant == null ? "" : l.Variant.Size!.Name,
                l.QuantityReceived, l.QuantityAccepted, l.QuantityRejected,
                Reason = l.RejectionReason == null ? null : l.RejectionReason.Name,
                l.UnitCost, l.InspectionNotes,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var names = await userNames.GetAsync(receipt.ReceivedById is null ? [] : [receipt.ReceivedById], cancellationToken).ConfigureAwait(false);

        return new GoodsReceiptDetails(receipt.Id, receipt.GrnNumber, receipt.PurchaseOrderId, receipt.PoNumber, receipt.SupplierName, receipt.SupplierCode,
            receipt.WarehouseName, receipt.SupplierInvoiceNumber, calendar.ToLocalTime(receipt.ReceivedAt),
            receipt.ReceivedById is null ? null : names.GetValueOrDefault(receipt.ReceivedById), receipt.Notes, receipt.AcceptedTotal,
            lines.Select(l => new GoodsReceiptLineView(l.Sku, l.ProductName, l.ColorName, l.SizeName, l.QuantityReceived, l.QuantityAccepted,
                l.QuantityRejected, l.Reason, l.UnitCost, PurchaseOrderLine.LineTotal(l.QuantityAccepted, l.UnitCost), l.InspectionNotes)).ToList(),
            receipt.PaidAmount, receipt.SupplierId, receipt.ReturnedAmount);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<int> Fail(string code, string message) => Result<int>.Fail(code, message);
}
