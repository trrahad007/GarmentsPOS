using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Reports;

/// <summary>
/// Employee sales and returns (RPT-05, permission <c>reports.employees</c>). Sales and returns come from
/// <see cref="SalesData"/> (completed sales on their date; returns on their completion day, against the original
/// salesperson), so totals agree with the sales report and P&amp;L. Discounts are line plus invoice discounts on those
/// sales (VAT-inclusive, as given at the till); override sales needed a manager's approval; cancelled sales are counted
/// by cancellation day; cash variance is counted − expected over register sessions the person opened that closed in the range.
/// </summary>
public sealed class EmployeeSalesReportService(IApplicationDbContext db, ICurrentUser currentUser, IBusinessCalendar calendar)
{
    public async Task<Result<EmployeeSalesReport>> GetAsync(EmployeeSalesReportQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!currentUser.HasPermission(Permissions.Reports.Employees))
        {
            return Result<EmployeeSalesReport>.Fail(ProfitAndLossErrors.Forbidden, "You can't see employee reports.");
        }

        if (query.Preset == DateRangePreset.Custom
            && (query.From is not { } customFrom || query.To is not { } customTo || customTo < customFrom
                || customTo.DayNumber - customFrom.DayNumber + 1 > ProfitAndLossService.MaxDays))
        {
            return Result<EmployeeSalesReport>.Fail(ProfitAndLossErrors.Range,
                $"Choose a start and an end date, the end not before the start and no more than {ProfitAndLossService.MaxDays} days apart.");
        }

        var range = calendar.Resolve(query.Preset, query.From, query.To);
        var utc = calendar.ToUtcRange(range);
        var (from, to) = (range.From, range.To);
        var showProfit = currentUser.HasPermission(Permissions.Reports.Profit);

        var (sales, returns) = await SalesData.LoadAsync(db, calendar, range, null, cancellationToken).ConfigureAwait(false);

        var discounts = await db.Sales.AsNoTracking()
            .Where(s => s.Status == SaleStatus.Completed && s.BusinessDate >= from && s.BusinessDate <= to)
            .Select(s => new { s.SalespersonId, s.LineDiscountTotal, s.InvoiceDiscount, Override = s.DiscountApprovedById != null })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var cancelled = await db.Sales.AsNoTracking()
            .Where(s => s.Status == SaleStatus.Cancelled && s.CancelledAt >= utc.StartUtc && s.CancelledAt < utc.EndUtcExclusive)
            .Select(s => s.SalespersonId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var sessions = await db.CashRegisterSessions.AsNoTracking()
            .Where(s => s.Status == CashRegisterSessionStatus.Closed && s.ClosedAt >= utc.StartUtc && s.ClosedAt < utc.EndUtcExclusive)
            .Select(s => new { s.OpenedByEmployeeId, s.Variance })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var ids = sales.Select(s => s.SalespersonId).Concat(returns.Select(r => r.SalespersonId)).Concat(cancelled)
            .Concat(sessions.Select(s => s.OpenedByEmployeeId)).Distinct().ToList();
        var names = await db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => ids.Contains(e.Id))
            .Select(e => new { e.Id, e.FullName, e.EmployeeCode })
            .ToDictionaryAsync(e => e.Id, cancellationToken).ConfigureAwait(false);

        var rows = ids.Select(id =>
            {
                var own = sales.Where(s => s.SalespersonId == id).ToList();
                var ownReturns = returns.Where(r => r.SalespersonId == id).ToList();
                var ownDiscounts = discounts.Where(d => d.SalespersonId == id).ToList();
                var ownSessions = sessions.Where(s => s.OpenedByEmployeeId == id).ToList();
                return new EmployeeSales(
                    id,
                    names.TryGetValue(id, out var n) ? n.FullName : $"Employee {id}",
                    names.TryGetValue(id, out var c) ? c.EmployeeCode : "—",
                    own.Count,
                    own.Sum(s => s.Lines.Sum(l => l.Quantity)),
                    own.Sum(s => s.Net),
                    ownReturns.Count,
                    ownReturns.Sum(r => r.Net),
                    ownDiscounts.Sum(d => d.LineDiscountTotal + d.InvoiceDiscount),
                    ownDiscounts.Count(d => d.Override),
                    cancelled.Count(x => x == id),
                    ownSessions.Count,
                    ownSessions.Sum(s => s.Variance ?? 0m),
                    showProfit ? own.Sum(s => s.Net - s.Cost) - ownReturns.Sum(r => r.Net - r.Cost) : null);
            })
            .OrderByDescending(e => e.NetSales).ThenBy(e => e.Name, StringComparer.Ordinal)
            .ToList();

        return Result<EmployeeSalesReport>.Success(new EmployeeSalesReport(range, showProfit, rows));
    }
}
