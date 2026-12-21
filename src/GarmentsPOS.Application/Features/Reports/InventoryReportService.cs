using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Reports;

/// <summary>
/// Inventory report (RPT-04, permission <c>reports.inventory</c>). Read-only; money summed in memory.
/// <list type="bullet">
/// <item>Stock value: today's positive balances at the variant's average cost and at its current selling price, by
/// warehouse and by category (removed products included while they still hold stock).</item>
/// <item>Movements: ledger rows in the range by type, units in and out, valued at their recorded unit cost.</item>
/// <item>Slow movers: items in stock today with no completed sale dated in the range (cancelled sales don't count),
/// largest cost value first; "last sold" is the latest completed sale's business date.</item>
/// <item>Refused or damaged goods still waiting for a decision (rejections register).</item>
/// </list>
/// </summary>
public sealed class InventoryReportService(IApplicationDbContext db, ICurrentUser currentUser, IBusinessCalendar calendar)
{
    public async Task<Result<InventoryReport>> GetAsync(InventoryReportQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!currentUser.HasPermission(Permissions.Reports.Inventory))
        {
            return Result<InventoryReport>.Fail(ProfitAndLossErrors.Forbidden, "You can't see inventory reports.");
        }

        if (query.Preset == DateRangePreset.Custom
            && (query.From is not { } customFrom || query.To is not { } customTo || customTo < customFrom
                || customTo.DayNumber - customFrom.DayNumber + 1 > ProfitAndLossService.MaxDays))
        {
            return Result<InventoryReport>.Fail(ProfitAndLossErrors.Range,
                $"Choose a start and an end date, the end not before the start and no more than {ProfitAndLossService.MaxDays} days apart.");
        }

        var range = calendar.Resolve(query.Preset, query.From, query.To);
        var utc = calendar.ToUtcRange(range);

        var balances = await db.StockBalances.IgnoreQueryFilters().AsNoTracking()
            .Where(b => b.QuantityOnHand > 0)
            .Select(b => new
            {
                b.VariantId, b.QuantityOnHand, Warehouse = b.Warehouse!.Name,
                Category = b.Variant!.Product!.Category!.Name, b.Variant.Sku, Product = b.Variant.Product.Name,
                b.Variant.AverageCost, b.Variant.SellingPrice,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        static decimal Money(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

        var byWarehouse = balances.GroupBy(b => b.Warehouse)
            .Select(g => new StockValueGroup(g.Key, g.Sum(b => b.QuantityOnHand), g.Select(b => b.VariantId).Distinct().Count(),
                g.Sum(b => Money(b.QuantityOnHand * b.AverageCost)), g.Sum(b => Money(b.QuantityOnHand * b.SellingPrice))))
            .OrderByDescending(g => g.CostValue).ThenBy(g => g.Name, StringComparer.Ordinal).ToList();
        var byCategory = balances.GroupBy(b => b.Category)
            .Select(g => new StockValueGroup(g.Key, g.Sum(b => b.QuantityOnHand), g.Select(b => b.VariantId).Distinct().Count(),
                g.Sum(b => Money(b.QuantityOnHand * b.AverageCost)), g.Sum(b => Money(b.QuantityOnHand * b.SellingPrice))))
            .OrderByDescending(g => g.CostValue).ThenBy(g => g.Name, StringComparer.Ordinal).ToList();

        var movementRows = await db.StockTransactions.AsNoTracking()
            .Where(t => t.OccurredAt >= utc.StartUtc && t.OccurredAt < utc.EndUtcExclusive)
            .Select(t => new { t.TransactionType, t.QuantityChange, t.UnitCost })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var movements = movementRows.GroupBy(t => t.TransactionType)
            .Select(g => new MovementTotal(g.Key, g.Count(),
                g.Where(t => t.QuantityChange > 0).Sum(t => t.QuantityChange),
                -g.Where(t => t.QuantityChange < 0).Sum(t => t.QuantityChange),
                g.Sum(t => Money(Math.Abs(t.QuantityChange) * (t.UnitCost ?? 0m)))))
            .OrderBy(m => m.Type).ToList();

        var inStock = balances.GroupBy(b => b.VariantId)
            .Select(g => new { VariantId = g.Key, g.First().Sku, g.First().Product, OnHand = g.Sum(b => b.QuantityOnHand), Cost = g.Sum(b => Money(b.QuantityOnHand * b.AverageCost)) })
            .ToList();
        var stockedIds = inStock.Select(v => v.VariantId).ToList();
        var lastSales = (await db.SaleLines.AsNoTracking()
                .Where(l => l.Sale!.Status == SaleStatus.Completed && stockedIds.Contains(l.VariantId))
                .GroupBy(l => l.VariantId)
                .Select(g => new { VariantId = g.Key, Last = g.Max(l => l.Sale!.BusinessDate) })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(s => s.VariantId, s => s.Last);
        var (rangeFrom, rangeTo) = (range.From, range.To);
        var soldInRange = (await db.SaleLines.AsNoTracking()
                .Where(l => l.Sale!.Status == SaleStatus.Completed && l.Sale.BusinessDate >= rangeFrom && l.Sale.BusinessDate <= rangeTo && stockedIds.Contains(l.VariantId))
                .Select(l => l.VariantId).Distinct()
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToHashSet();
        var slow = inStock.Where(v => !soldInRange.Contains(v.VariantId))
            .OrderByDescending(v => v.Cost).ThenBy(v => v.Sku, StringComparer.Ordinal)
            .Select(v => new SlowMover(v.Sku, v.Product, v.OnHand, v.Cost,
                lastSales.TryGetValue(v.VariantId, out var last) ? last : null))
            .ToList();

        var waiting = await db.Rejections.AsNoTracking().Where(r => r.QuantityResolved < r.Quantity)
            .Select(r => r.Quantity - r.QuantityResolved).ToListAsync(cancellationToken).ConfigureAwait(false);

        return Result<InventoryReport>.Success(new InventoryReport(
            range, byWarehouse, byCategory, movements, slow.Take(InventoryReport.SlowMoversShown).ToList(), slow.Count, slow.Sum(v => v.CostValue),
            waiting.Count, waiting.Sum()));
    }
}
