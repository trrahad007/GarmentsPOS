using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.Purchasing;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Reports;

/// <summary>
/// Sales figures for dashboards and reports (DSH-02, RPT-01). Everyone with <c>reports.sales</c> sees all sales; holders
/// of <c>reports.sales.own</c> only see their own (as salesperson). Money is summed in memory.
/// </summary>
public sealed class SalesSummaryService(IApplicationDbContext db, ICurrentUser currentUser, IBusinessCalendar calendar)
{
    public const int MaxDays = 366;
    public const int TopProductCount = 5;

    /// <summary>Resolves a preset or a custom range (checked: start ≤ end, at most <see cref="MaxDays"/>).</summary>
    public Result<DateRange> ResolveRange(DateRangePreset preset, DateOnly? from, DateOnly? to)
    {
        if (preset == DateRangePreset.Custom
            && (from is not { } customFrom || to is not { } customTo || customTo < customFrom || customTo.DayNumber - customFrom.DayNumber + 1 > MaxDays))
        {
            return Result<DateRange>.Fail("report.range", $"Choose a start and an end date, the end not before the start and no more than {MaxDays} days apart.");
        }

        return Result<DateRange>.Success(calendar.Resolve(preset, from, to));
    }

    public async Task<Result<SalesSummary>> GetAsync(SalesSummaryQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        int? own;
        if (currentUser.HasPermission(Permissions.Reports.Sales))
        {
            own = null;
        }
        else if (currentUser.HasPermission(Permissions.Reports.SalesOwn))
        {
            own = currentUser.EmployeeId ?? 0; // a login with no employee record has no sales of its own
        }
        else
        {
            return Result<SalesSummary>.Fail("report.forbidden", "You can't see sales figures.");
        }

        var range = ResolveRange(query.Preset, query.From, query.To);
        if (range.IsFailure)
        {
            return Result<SalesSummary>.Fail(range.Errors[0]);
        }

        return Result<SalesSummary>.Success(await BuildAsync(range.Value, query.Preset, own, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The manager dashboard: sales plus balances and approvals waiting (needs <c>dashboards.manager</c>).</summary>
    public async Task<Result<ManagerOverview>> GetManagerOverviewAsync(SalesSummaryQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!currentUser.HasPermission(Permissions.Dashboards.Manager))
        {
            return Result<ManagerOverview>.Fail("report.forbidden", "You can't see the manager dashboard.");
        }

        var range = ResolveRange(query.Preset, query.From, query.To);
        if (range.IsFailure)
        {
            return Result<ManagerOverview>.Fail(range.Errors[0]);
        }

        var sales = await BuildAsync(range.Value, query.Preset, null, cancellationToken).ConfigureAwait(false);
        var dues = await db.Sales.AsNoTracking().Where(s => s.Status == SaleStatus.Completed && s.DueAmount > 0m)
            .Select(s => new { s.CustomerId, s.DueAmount }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var receipts = await db.GoodsReceipts.AsNoTracking().Select(g => new { g.SupplierId, Owed = g.AcceptedTotal - g.ReturnedAmount - g.PaidAmount })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var payables = receipts.GroupBy(r => r.SupplierId).Sum(g => Math.Max(0m, g.Sum(r => r.Owed)));
        var approvals = new PendingApprovals(
            await db.PurchaseOrders.CountAsync(p => p.Status == PurchaseOrderStatus.PendingApproval, cancellationToken).ConfigureAwait(false),
            await db.SalesReturns.CountAsync(r => r.Status == SalesReturnStatus.PendingApproval, cancellationToken).ConfigureAwait(false),
            await db.StockAdjustments.CountAsync(a => a.Status == StockAdjustmentStatus.PendingApproval, cancellationToken).ConfigureAwait(false),
            await db.PurchaseReturns.CountAsync(r => r.Status == PurchaseReturnStatus.PendingApproval, cancellationToken).ConfigureAwait(false));
        var openRegisters = await db.CashRegisterSessions.CountAsync(s => s.Status == CashRegisterSessionStatus.Open, cancellationToken).ConfigureAwait(false);
        return Result<ManagerOverview>.Success(new ManagerOverview(sales, dues.Sum(d => d.DueAmount), dues.Select(d => d.CustomerId).Distinct().Count(),
            payables, openRegisters, approvals));
    }

    private async Task<SalesSummary> BuildAsync(DateRange range, DateRangePreset preset, int? salespersonId, CancellationToken cancellationToken)
    {
        var (sales, returns) = await SalesData.LoadAsync(db, calendar, range, salespersonId, cancellationToken).ConfigureAwait(false);

        var days = new List<SalesDay>();
        for (var day = range.From; day <= range.To; day = day.AddDays(1))
        {
            var daySales = sales.Where(s => s.Date == day).ToList();
            var dayReturns = returns.Where(r => r.Date == day).ToList();
            days.Add(new SalesDay(day, daySales.Count,
                daySales.Sum(s => s.Lines.Sum(l => l.Quantity)) - dayReturns.Sum(r => r.Lines.Sum(l => l.Quantity)),
                daySales.Sum(s => s.Net), dayReturns.Count, dayReturns.Sum(r => r.Net),
                daySales.Sum(s => s.Tax) - dayReturns.Sum(r => r.Tax),
                daySales.Sum(s => s.Cost) - dayReturns.Sum(r => r.Cost)));
        }

        var netLines = sales.SelectMany(s => s.Lines).Select(l => (l.ProductId, l.ProductName, l.CategoryName, l.Quantity, l.Net))
            .Concat(returns.SelectMany(r => r.Lines).Select(l => (l.ProductId, l.ProductName, l.CategoryName, Quantity: -l.Quantity, Net: -l.Net)))
            .ToList();
        var categories = netLines.GroupBy(l => l.CategoryName)
            .Select(g => new CategorySales(g.Key, g.Sum(l => l.Quantity), g.Sum(l => l.Net)))
            .OrderByDescending(c => c.NetRevenue).ThenBy(c => c.Category).ToList();
        var top = netLines
            .GroupBy(l => l.ProductId)
            .Select(g => new TopProduct(g.Key, g.First().ProductName, g.Sum(l => l.Quantity), g.Sum(l => l.Net)))
            .Where(p => p.Units > 0)
            .OrderByDescending(p => p.NetRevenue).ThenBy(p => p.ProductName)
            .Take(TopProductCount)
            .ToList();

        // Money taken for these sales, by method (refunds of cancelled sales and returns are not netted here).
        var saleIds = sales.Select(s => s.Id).ToList();
        var payments = await db.PaymentAllocations.AsNoTracking()
            .Where(a => a.SaleId != null && saleIds.Contains(a.SaleId.Value) && a.Payment!.Status == PaymentStatus.Posted && a.Payment.Direction == PaymentDirection.Inbound)
            .Select(a => new { Method = a.Payment!.PaymentMethod!.Name, a.Amount })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return new SalesSummary(range, preset, sales.Count, sales.Sum(s => s.Lines.Sum(l => l.Quantity)) - returns.Sum(r => r.Lines.Sum(l => l.Quantity)),
            sales.Sum(s => s.Net), returns.Count, returns.Sum(r => r.Net), sales.Sum(s => s.Cost) - returns.Sum(r => r.Cost), days, top,
            payments.GroupBy(p => p.Method).Select(g => new PaymentMix(g.Key, g.Sum(p => p.Amount))).OrderByDescending(p => p.Amount).ToList(),
            categories, sales.Sum(s => s.Tax) - returns.Sum(r => r.Tax));
    }
}
