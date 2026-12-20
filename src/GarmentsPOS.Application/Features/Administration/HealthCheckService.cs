using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Administration;

/// <summary>
/// The ledger health check (SYS-03), permission <c>system.health</c> (Admin): every stock balance must equal the sum
/// of its ledger rows, and every paid-amount cache must equal its posted payments. Read-only; it reports and never repairs.
/// </summary>
public sealed class HealthCheckService(
    IApplicationDbContext db,
    StockService stock,
    PaymentService payments,
    ICurrentUser currentUser,
    IClock clock,
    IBusinessCalendar calendar)
{
    /// <summary>The report; null without <c>system.health</c>.</summary>
    public async Task<HealthReport?> RunAsync(CancellationToken cancellationToken = default)
    {
        if (!currentUser.HasPermission(Permissions.Administration.SystemHealth))
        {
            return null;
        }

        var stockMismatches = await stock.FindMismatchesAsync(cancellationToken).ConfigureAwait(false);
        var variantIds = stockMismatches.Select(m => m.VariantId).Distinct().ToList();
        var warehouseIds = stockMismatches.Select(m => m.WarehouseId).Distinct().ToList();
        var skus = await db.ProductVariants.IgnoreQueryFilters().AsNoTracking().Where(v => variantIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.Sku, cancellationToken).ConfigureAwait(false);
        var warehouses = await db.Warehouses.IgnoreQueryFilters().AsNoTracking().Where(w => warehouseIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, w => w.Name, cancellationToken).ConfigureAwait(false);
        var stockIssues = stockMismatches
            .Select(m => new StockHealthIssue(skus.GetValueOrDefault(m.VariantId) ?? $"Variant {m.VariantId}", warehouses.GetValueOrDefault(m.WarehouseId) ?? $"Warehouse {m.WarehouseId}", m.QuantityOnHand, m.LedgerTotal))
            .ToList();

        var paymentMismatches = await payments.FindReceiptMismatchesAsync(cancellationToken).ConfigureAwait(false);
        var receiptIds = paymentMismatches.Where(m => m.Target == AllocationTarget.GoodsReceipt).Select(m => m.DocumentId).ToList();
        var saleIds = paymentMismatches.Where(m => m.Target == AllocationTarget.Sale).Select(m => m.DocumentId).ToList();
        var returnIds = paymentMismatches.Where(m => m.Target == AllocationTarget.SalesReturn).Select(m => m.DocumentId).ToList();
        var grns = await db.GoodsReceipts.AsNoTracking().Where(g => receiptIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.GrnNumber, cancellationToken).ConfigureAwait(false);
        var invoices = await db.Sales.AsNoTracking().Where(s => saleIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.InvoiceNumber, cancellationToken).ConfigureAwait(false);
        var returns = await db.SalesReturns.AsNoTracking().Where(r => returnIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.ReturnNumber, cancellationToken).ConfigureAwait(false);
        var paymentIssues = paymentMismatches.Select(m => new PaymentHealthIssue(
                m.Target switch
                {
                    AllocationTarget.GoodsReceipt => grns.GetValueOrDefault(m.DocumentId) ?? $"Receipt {m.DocumentId}",
                    AllocationTarget.Sale => invoices.GetValueOrDefault(m.DocumentId) ?? $"Sale {m.DocumentId}",
                    _ => returns.GetValueOrDefault(m.DocumentId) ?? $"Return {m.DocumentId}",
                },
                m.Cached, m.FromAllocations))
            .ToList();

        return new HealthReport(calendar.ToLocalTime(clock.UtcNow), stockIssues, paymentIssues);
    }
}
