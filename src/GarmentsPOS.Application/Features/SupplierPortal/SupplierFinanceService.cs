using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.SupplierPortal;

/// <summary>
/// The supplier portal's money side (SUP-03): receipts of their goods, payments made to them, approved returns and the
/// balance. Everything is filtered by the signed-in user's supplier (the claim, never the request) and needs
/// <c>supplierportal.finance.view</c>. Supplier-facing records carry no internal notes, staff names or average costs;
/// unit costs are the prices agreed on the supplier's own orders. Money is summed in memory.
/// </summary>
public sealed class SupplierFinanceService(IApplicationDbContext db, ICurrentUser currentUser, IBusinessCalendar calendar)
{
    public const int RecentRows = 50;

    public async Task<SupplierAccountView?> GetAccountAsync(CancellationToken cancellationToken = default)
    {
        if (SupplierId is not { } supplierId)
        {
            return null;
        }

        var receipts = await db.GoodsReceipts.AsNoTracking().Where(g => g.SupplierId == supplierId)
            .OrderByDescending(g => g.ReceivedOn).ThenByDescending(g => g.Id)
            .Select(g => new SupplierReceiptRow(g.Id, g.GrnNumber, g.ReceivedOn, g.SupplierInvoiceNumber, g.PurchaseOrder!.PoNumber, g.AcceptedTotal, g.ReturnedAmount, g.PaidAmount))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.SupplierId == supplierId && p.Direction == PaymentDirection.Outbound && p.Status == PaymentStatus.Posted)
            .OrderByDescending(p => p.PaidAt).ThenByDescending(p => p.Id).Take(RecentRows)
            .Select(p => new
            {
                p.PaymentNumber, p.PaidAt, Method = p.PaymentMethod!.Name, p.TransactionReference, p.Amount,
                Receipts = p.Allocations.Where(a => a.GoodsReceiptId != null).Select(a => a.GoodsReceipt!.GrnNumber).ToList(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var returns = await db.PurchaseReturns.AsNoTracking()
            .Where(r => r.SupplierId == supplierId && (r.Status == PurchaseReturnStatus.Approved || r.Status == PurchaseReturnStatus.Dispatched))
            .OrderByDescending(r => r.ApprovedAt).ThenByDescending(r => r.Id).Take(RecentRows)
            .Select(r => new
            {
                r.ReturnNumber, ApprovedAt = r.ApprovedAt!.Value, r.GoodsReceipt!.GrnNumber, r.Status, Items = r.Lines.Sum(l => l.Quantity),
                r.CreditAmount, r.DispatchReference, r.Reason,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return new SupplierAccountView(
            new SupplierBalance(receipts.Sum(r => r.Accepted), receipts.Sum(r => r.Returned), receipts.Sum(r => r.Paid)),
            receipts.Take(RecentRows).ToList(),
            payments.Select(p => new SupplierPaymentRow(p.PaymentNumber, calendar.ToBusinessDate(p.PaidAt), p.Method, p.TransactionReference, p.Amount, p.Receipts)).ToList(),
            returns.Select(r => new SupplierReturnRow(r.ReturnNumber, calendar.ToBusinessDate(r.ApprovedAt), r.GrnNumber, r.Status, r.Items, r.CreditAmount, r.DispatchReference, r.Reason)).ToList());
    }

    /// <summary>One of the supplier's own receipts; anyone else's behaves as missing.</summary>
    public async Task<SupplierReceiptDetails?> GetReceiptAsync(int id, CancellationToken cancellationToken = default)
    {
        if (SupplierId is not { } supplierId)
        {
            return null;
        }

        var receipt = await db.GoodsReceipts.AsNoTracking().Where(g => g.Id == id && g.SupplierId == supplierId)
            .Select(g => new SupplierReceiptRow(g.Id, g.GrnNumber, g.ReceivedOn, g.SupplierInvoiceNumber, g.PurchaseOrder!.PoNumber, g.AcceptedTotal, g.ReturnedAmount, g.PaidAmount))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (receipt is null)
        {
            return null;
        }

        var lines = await db.GoodsReceiptLines.AsNoTracking().IgnoreQueryFilters().Where(l => l.GoodsReceiptId == id).OrderBy(l => l.Id)
            .Select(l => new SupplierReceiptLine(l.Variant!.Sku, l.Variant.Product!.Name, l.Variant.Color!.Name, l.Variant.Size!.Name, l.QuantityAccepted,
                l.QuantityRejected, l.RejectionReason == null ? null : l.RejectionReason.Name, l.UnitCost))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new SupplierReceiptDetails(receipt, lines);
    }

    /// <summary>The balance alone, for the dashboard; null without the permission or a supplier.</summary>
    public async Task<SupplierBalance?> GetBalanceAsync(CancellationToken cancellationToken = default)
    {
        if (SupplierId is not { } supplierId)
        {
            return null;
        }

        var rows = await db.GoodsReceipts.AsNoTracking().Where(g => g.SupplierId == supplierId)
            .Select(g => new { g.AcceptedTotal, g.ReturnedAmount, g.PaidAmount }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new SupplierBalance(rows.Sum(r => r.AcceptedTotal), rows.Sum(r => r.ReturnedAmount), rows.Sum(r => r.PaidAmount));
    }

    private int? SupplierId => currentUser.HasPermission(Permissions.SupplierPortal.FinanceView) ? currentUser.SupplierId : null;
}
