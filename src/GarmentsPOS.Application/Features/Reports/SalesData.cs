using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Reports;

/// <summary>A sold or returned line, excluding VAT, with its recorded cost.</summary>
internal sealed record LineFact(int ProductId, string ProductName, string CategoryName, int Quantity, decimal Net, decimal Cost);

internal sealed record SaleFact(int Id, DateOnly Date, int SalespersonId, decimal Net, decimal Tax, decimal Cost, IReadOnlyList<LineFact> Lines);

internal sealed record ReturnFact(DateOnly Date, int SalespersonId, decimal Net, decimal Tax, decimal Cost, IReadOnlyList<LineFact> Lines);

/// <summary>
/// Loads completed sales and completed returns for a range of business dates, shared by every sales figure
/// (BUSINESS_WORKFLOWS §9): sales on their business date, returns on the day they were completed (approval day when a
/// manager approved them), amounts excluding VAT, costs as recorded on the sale and return lines.
/// </summary>
internal static class SalesData
{
    public static decimal Round(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    public static async Task<(IReadOnlyList<SaleFact> Sales, IReadOnlyList<ReturnFact> Returns)> LoadAsync(
        IApplicationDbContext db, IBusinessCalendar calendar, DateRange range, int? salespersonId, CancellationToken cancellationToken)
    {
        var utc = calendar.ToUtcRange(range);
        var (from, to) = (range.From, range.To);
        var saleQuery = db.Sales.AsNoTracking().Where(s => s.Status == SaleStatus.Completed && s.BusinessDate >= from && s.BusinessDate <= to);
        if (salespersonId is { } seller)
        {
            saleQuery = saleQuery.Where(s => s.SalespersonId == seller);
        }

        var sales = await saleQuery
            .Select(s => new
            {
                s.Id, s.BusinessDate, s.SalespersonId, s.GrandTotal, s.TaxTotal,
                Lines = s.Lines.Select(l => new { l.Variant!.ProductId, ProductName = l.Variant.Product!.Name, CategoryName = l.Variant.Product.Category!.Name, l.Quantity, l.LineTotal, l.TaxAmount, l.UnitCost }).ToList(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var returnQuery = db.SalesReturns.AsNoTracking().Where(r => r.Status == SalesReturnStatus.Completed
            && ((r.BusinessDate >= from && r.BusinessDate <= to) || (r.ApprovedAt >= utc.StartUtc && r.ApprovedAt < utc.EndUtcExclusive)));
        if (salespersonId is { } returnSeller)
        {
            returnQuery = returnQuery.Where(r => r.Sale!.SalespersonId == returnSeller);
        }

        var returns = await returnQuery
            .Select(r => new
            {
                r.BusinessDate, r.ApprovedAt, r.Sale!.SalespersonId,
                Lines = r.Lines.Select(l => new
                {
                    l.SaleLine!.Variant!.ProductId, ProductName = l.SaleLine.Variant.Product!.Name, CategoryName = l.SaleLine.Variant.Product.Category!.Name, l.Quantity, l.RefundAmount, l.UnitCost,
                    l.SaleLine.TaxAmount, SoldQuantity = l.SaleLine.Quantity,
                }).ToList(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var saleFacts = sales.Select(s => new SaleFact(s.Id, s.BusinessDate, s.SalespersonId, s.GrandTotal - s.TaxTotal, s.TaxTotal,
                s.Lines.Sum(l => Round(l.Quantity * l.UnitCost)),
                s.Lines.Select(l => new LineFact(l.ProductId, l.ProductName, l.CategoryName, l.Quantity, l.LineTotal - l.TaxAmount, Round(l.Quantity * l.UnitCost))).ToList()))
            .ToList();
        var returnFacts = returns
            .Select(r => new { Date = r.ApprovedAt is { } approved ? calendar.ToBusinessDate(approved) : r.BusinessDate, r.SalespersonId, r.Lines })
            .Where(r => r.Date >= from && r.Date <= to)
            .Select(r =>
            {
                var lines = r.Lines.Select(l =>
                {
                    var tax = l.SoldQuantity == 0 ? 0m : Round(l.TaxAmount * l.Quantity / l.SoldQuantity);
                    return (Fact: new LineFact(l.ProductId, l.ProductName, l.CategoryName, l.Quantity, l.RefundAmount - tax, Round(l.Quantity * l.UnitCost)), Tax: tax);
                }).ToList();
                return new ReturnFact(r.Date, r.SalespersonId, lines.Sum(l => l.Fact.Net), lines.Sum(l => l.Tax), lines.Sum(l => l.Fact.Cost), lines.Select(l => l.Fact).ToList());
            })
            .ToList();
        return (saleFacts, returnFacts);
    }
}
