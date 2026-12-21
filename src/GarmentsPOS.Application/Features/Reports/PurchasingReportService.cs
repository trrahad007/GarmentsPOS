using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Reports;

/// <summary>
/// Purchase and supplier report (RPT-03, permission <c>reports.purchasing</c>). Read-only; money summed in memory.
/// <list type="bullet">
/// <item>Orders: purchase orders dated in the range that reached approval (drafts, pending and rejected ones are left
/// out); cancelled orders are counted separately and not in the ordered value.</item>
/// <item>Receipts: goods receipts on their Dhaka receiving day — accepted value and units, refused units and reasons;
/// a receipt is late when received after its order's expected delivery date.</item>
/// <item>Returned: approved or dispatched purchase returns, on their approval day, at their credit amount.</item>
/// <item>Paid (posted outbound supplier payments in the range) and owed now (accepted − returned − paid over all
/// receipts) only with <c>finance.balances.view</c>.</item>
/// </list>
/// </summary>
public sealed class PurchasingReportService(IApplicationDbContext db, ICurrentUser currentUser, IBusinessCalendar calendar)
{
    private static readonly PurchaseOrderStatus[] NotPlaced = [PurchaseOrderStatus.Draft, PurchaseOrderStatus.PendingApproval, PurchaseOrderStatus.Rejected];

    public async Task<Result<PurchasingReport>> GetAsync(PurchasingReportQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!currentUser.HasPermission(Permissions.Reports.Purchasing))
        {
            return Result<PurchasingReport>.Fail(ProfitAndLossErrors.Forbidden, "You can't see purchasing reports.");
        }

        if (query.Preset == DateRangePreset.Custom
            && (query.From is not { } customFrom || query.To is not { } customTo || customTo < customFrom
                || customTo.DayNumber - customFrom.DayNumber + 1 > ProfitAndLossService.MaxDays))
        {
            return Result<PurchasingReport>.Fail(ProfitAndLossErrors.Range,
                $"Choose a start and an end date, the end not before the start and no more than {ProfitAndLossService.MaxDays} days apart.");
        }

        var range = calendar.Resolve(query.Preset, query.From, query.To);
        var utc = calendar.ToUtcRange(range);
        var (from, to) = (range.From, range.To);
        var showMoney = currentUser.HasPermission(Permissions.Finance.BalancesView);
        var supplierFilter = query.SupplierId;

        var orders = await db.PurchaseOrders.AsNoTracking()
            .Where(p => p.OrderDate >= from && p.OrderDate <= to && !NotPlaced.Contains(p.Status))
            .Where(p => supplierFilter == null || p.SupplierId == supplierFilter)
            .Select(p => new { p.SupplierId, p.Status, p.TotalAmount })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var receipts = await db.GoodsReceipts.AsNoTracking()
            .Where(g => g.ReceivedOn >= from && g.ReceivedOn <= to)
            .Where(g => supplierFilter == null || g.SupplierId == supplierFilter)
            .Select(g => new
            {
                g.SupplierId, g.AcceptedTotal, g.ReceivedOn, Expected = g.PurchaseOrder!.ExpectedDeliveryDate,
                Lines = g.Lines.Select(l => new { l.QuantityAccepted, l.QuantityRejected, Reason = l.RejectionReason == null ? null : l.RejectionReason.Name }).ToList(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var returns = await db.PurchaseReturns.AsNoTracking()
            .Where(r => (r.Status == PurchaseReturnStatus.Approved || r.Status == PurchaseReturnStatus.Dispatched)
                && r.ApprovedAt >= utc.StartUtc && r.ApprovedAt < utc.EndUtcExclusive)
            .Where(r => supplierFilter == null || r.SupplierId == supplierFilter)
            .Select(r => new { r.SupplierId, r.CreditAmount })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var payments = showMoney
            ? await db.Payments.AsNoTracking()
                .Where(p => p.Direction == PaymentDirection.Outbound && p.Status == PaymentStatus.Posted && p.SupplierId != null
                    && p.BusinessDate >= from && p.BusinessDate <= to)
                .Where(p => supplierFilter == null || p.SupplierId == supplierFilter)
                .Select(p => new { SupplierId = p.SupplierId!.Value, p.Amount })
                .ToListAsync(cancellationToken).ConfigureAwait(false)
            : [];

        var active = orders.Select(o => o.SupplierId).Concat(receipts.Select(r => r.SupplierId)).Concat(returns.Select(r => r.SupplierId))
            .Concat(payments.Select(p => p.SupplierId)).Distinct().ToList();

        var owed = showMoney && active.Count > 0
            ? (await db.GoodsReceipts.AsNoTracking().Where(g => active.Contains(g.SupplierId))
                    .Select(g => new { g.SupplierId, g.AcceptedTotal, g.ReturnedAmount, g.PaidAmount })
                    .ToListAsync(cancellationToken).ConfigureAwait(false))
                .GroupBy(g => g.SupplierId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.AcceptedTotal - x.ReturnedAmount - x.PaidAmount))
            : [];

        var names = await db.Suppliers.IgnoreQueryFilters().AsNoTracking().Where(s => active.Contains(s.Id))
            .Select(s => new { s.Id, s.SupplierName, s.SupplierCode })
            .ToDictionaryAsync(s => s.Id, cancellationToken).ConfigureAwait(false);

        var rows = active.Select(id =>
            {
                var placed = orders.Where(o => o.SupplierId == id && o.Status != PurchaseOrderStatus.Cancelled).ToList();
                var received = receipts.Where(r => r.SupplierId == id).ToList();
                return new SupplierPurchasing(
                    id,
                    names.TryGetValue(id, out var n) ? n.SupplierName : $"Supplier {id}",
                    names.TryGetValue(id, out var c) ? c.SupplierCode : "—",
                    placed.Count,
                    placed.Sum(o => o.TotalAmount),
                    received.Count,
                    received.Count(r => r.Expected is { } expected && r.ReceivedOn > expected),
                    received.Sum(r => r.AcceptedTotal),
                    received.Sum(r => r.Lines.Sum(l => l.QuantityAccepted)),
                    received.Sum(r => r.Lines.Sum(l => l.QuantityRejected)),
                    returns.Where(r => r.SupplierId == id).Sum(r => r.CreditAmount),
                    showMoney ? payments.Where(p => p.SupplierId == id).Sum(p => p.Amount) : null,
                    showMoney ? owed.GetValueOrDefault(id) : null);
            })
            .Where(r => r.Orders > 0 || r.Receipts > 0 || r.Returned != 0m || (r.Paid ?? 0m) != 0m)
            .OrderByDescending(r => r.Accepted).ThenByDescending(r => r.Ordered).ThenBy(r => r.Supplier, StringComparer.Ordinal)
            .ToList();

        var reasons = receipts.SelectMany(r => r.Lines).Where(l => l.QuantityRejected > 0)
            .GroupBy(l => l.Reason ?? "No reason recorded")
            .Select(g => new RejectionReasonTotal(g.Key, g.Sum(l => l.QuantityRejected)))
            .OrderByDescending(r => r.Units).ThenBy(r => r.Reason, StringComparer.Ordinal)
            .ToList();

        return Result<PurchasingReport>.Success(new PurchasingReport(
            range, showMoney, orders.Count(o => o.Status == PurchaseOrderStatus.Cancelled), rows, reasons));
    }
}
