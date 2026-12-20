using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Reports;

/// <summary>
/// Profit and loss (RPT-02, permission <c>reports.profit</c>). Read-only; money is summed in memory because SQLite can't
/// sum decimals. Definitions (BUSINESS_WORKFLOWS §9, all excluding VAT):
/// <list type="bullet">
/// <item>Gross sales: <c>GrandTotal − TaxTotal</c> of completed sales on their business date (cancelled sales excluded).</item>
/// <item>Returns: refunded line amounts less their share of the line's VAT, on the date the return was completed.</item>
/// <item>Cost of goods sold: sale-line <c>UnitCost × Quantity</c>, less returned quantities at their recorded cost.</item>
/// <item>Stock losses: approved adjustments at their posted cost (found goods count as gains; damaged goods held in the
/// rejections register are left out until scrapped) plus scrapped rejections that came from the shop's own stock or a
/// customer return (goods refused at receiving were never paid for).</item>
/// <item>Expenses: posted (not voided) expenses dated in the range.</item>
/// </list>
/// </summary>
public sealed class ProfitAndLossService(IApplicationDbContext db, ICurrentUser currentUser, IBusinessCalendar calendar)
{
    public const int MaxDays = 366;

    public async Task<Result<ProfitAndLossReport>> GetAsync(ProfitAndLossQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!currentUser.HasPermission(Permissions.Reports.Profit))
        {
            return Result<ProfitAndLossReport>.Fail(ProfitAndLossErrors.Forbidden, "You can't see profit and loss.");
        }

        if (query.Preset == DateRangePreset.Custom
            && (query.From is not { } customFrom || query.To is not { } customTo || customTo < customFrom || customTo.DayNumber - customFrom.DayNumber + 1 > MaxDays))
        {
            return Result<ProfitAndLossReport>.Fail(ProfitAndLossErrors.Range, $"Choose a start and an end date, the end not before the start and no more than {MaxDays} days apart.");
        }

        var range = calendar.Resolve(query.Preset, query.From, query.To);
        var utc = calendar.ToUtcRange(range);
        var (from, to) = (range.From, range.To);

        var sales = await db.Sales.AsNoTracking()
            .Where(s => s.Status == SaleStatus.Completed && s.BusinessDate >= from && s.BusinessDate <= to)
            .Select(s => new { s.BusinessDate, s.GrandTotal, s.TaxTotal, Cost = s.Lines.Select(l => new { l.UnitCost, l.Quantity }).ToList() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        // A return counts on the day it was completed: approval day when a manager approved it, else the day it was taken.
        var returns = (await db.SalesReturns.AsNoTracking()
                .Where(r => r.Status == SalesReturnStatus.Completed
                    && ((r.BusinessDate >= from && r.BusinessDate <= to) || (r.ApprovedAt >= utc.StartUtc && r.ApprovedAt < utc.EndUtcExclusive)))
                .Select(r => new
                {
                    r.Id, r.BusinessDate, r.ApprovedAt,
                    Lines = r.Lines.Select(l => new { l.Quantity, l.RefundAmount, l.UnitCost, l.SaleLine!.TaxAmount, SoldQuantity = l.SaleLine.Quantity }).ToList(),
                })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(r => new { Date = r.ApprovedAt is { } approved ? calendar.ToBusinessDate(approved) : r.BusinessDate, r.Lines })
            .Where(r => r.Date >= from && r.Date <= to)
            .ToList();

        var adjustments = (await db.StockAdjustments.AsNoTracking()
                .Where(a => a.Status == StockAdjustmentStatus.Approved && a.ApprovedAt >= utc.StartUtc && a.ApprovedAt < utc.EndUtcExclusive)
                .Select(a => new
                {
                    ApprovedAt = a.ApprovedAt!.Value, Held = a.RejectionReasonId != null,
                    Lines = a.Lines.Select(l => new { l.QuantityChange, l.UnitCost }).ToList(),
                })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(a => new
            {
                Date = calendar.ToBusinessDate(a.ApprovedAt),
                Loss = -a.Lines.Where(l => !(a.Held && l.QuantityChange < 0)).Sum(l => decimal.Round(l.QuantityChange * (l.UnitCost ?? 0m), 2, MidpointRounding.AwayFromZero)),
            })
            .ToList();

        var scrapped = (await db.RejectionResolutions.AsNoTracking()
                .Where(r => r.Disposition == RejectionDisposition.Scrapped && r.Rejection!.SourceType != RejectionSource.GoodsReceipt
                    && r.ResolvedAt >= utc.StartUtc && r.ResolvedAt < utc.EndUtcExclusive)
                .Select(r => new { r.ResolvedAt, r.Quantity, r.UnitCost })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(r => new { Date = calendar.ToBusinessDate(r.ResolvedAt), Loss = decimal.Round(r.Quantity * r.UnitCost, 2, MidpointRounding.AwayFromZero) })
            .ToList();

        var expenses = await db.Expenses.AsNoTracking()
            .Where(e => e.Status == ExpenseStatus.Posted && e.ExpenseDate >= from && e.ExpenseDate <= to)
            .Select(e => new { e.ExpenseDate, Category = e.ExpenseCategory!.Name, e.Amount })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        static decimal Cost(int quantity, decimal unitCost) => decimal.Round(quantity * unitCost, 2, MidpointRounding.AwayFromZero);
        static decimal ReturnTax(int quantity, decimal lineTax, int soldQuantity) =>
            soldQuantity == 0 ? 0m : decimal.Round(lineTax * quantity / soldQuantity, 2, MidpointRounding.AwayFromZero);

        var saleRows = sales.Select(s => new { Date = s.BusinessDate, Net = s.GrandTotal - s.TaxTotal, s.TaxTotal, Cost = s.Cost.Sum(l => Cost(l.Quantity, l.UnitCost)) }).ToList();
        var returnRows = returns.Select(r => new
        {
            r.Date,
            Tax = r.Lines.Sum(l => ReturnTax(l.Quantity, l.TaxAmount, l.SoldQuantity)),
            Refund = r.Lines.Sum(l => l.RefundAmount),
            Cost = r.Lines.Sum(l => Cost(l.Quantity, l.UnitCost)),
        }).Select(r => new { r.Date, Net = r.Refund - r.Tax, r.Tax, r.Cost }).ToList();

        var days = saleRows.Select(s => s.Date).Concat(returnRows.Select(r => r.Date)).Concat(adjustments.Select(a => a.Date))
            .Concat(scrapped.Select(s => s.Date)).Concat(expenses.Select(e => e.ExpenseDate))
            .Distinct().Order()
            .Select(d => new ProfitAndLossDay(d,
                saleRows.Where(s => s.Date == d).Sum(s => s.Net) - returnRows.Where(r => r.Date == d).Sum(r => r.Net),
                saleRows.Where(s => s.Date == d).Sum(s => s.Cost) - returnRows.Where(r => r.Date == d).Sum(r => r.Cost),
                adjustments.Where(a => a.Date == d).Sum(a => a.Loss) + scrapped.Where(s => s.Date == d).Sum(s => s.Loss),
                expenses.Where(e => e.ExpenseDate == d).Sum(e => e.Amount)))
            .ToList();

        return Result<ProfitAndLossReport>.Success(new ProfitAndLossReport(
            range, query.Preset,
            saleRows.Count, saleRows.Sum(s => s.Net),
            returnRows.Count, returnRows.Sum(r => r.Net),
            saleRows.Sum(s => s.Cost), returnRows.Sum(r => r.Cost),
            adjustments.Sum(a => a.Loss), scrapped.Sum(s => s.Loss),
            expenses.GroupBy(e => e.Category).Select(g => new ExpenseByCategory(g.Key, g.Sum(e => e.Amount))).OrderByDescending(e => e.Amount).ThenBy(e => e.Category).ToList(),
            saleRows.Sum(s => s.TaxTotal) - returnRows.Sum(r => r.Tax),
            days));
    }
}
