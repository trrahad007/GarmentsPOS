using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Common.Validation;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Sales;

/// <summary>
/// Invoice history and single invoices (POS-05). Holders of <c>sales.view.all</c> see every sale; holders of
/// <c>sales.view.own</c> see the sales they made (docs/ROLE_PERMISSIONS.md). A sale someone may not see behaves as missing.
/// </summary>
public sealed class SaleQueryService(IApplicationDbContext db, ICurrentUser currentUser, IUserNames userNames, IBusinessCalendar calendar)
{
    /// <summary>Whether the current user sees everyone's sales (the list then shows who sold each one).</summary>
    public bool SeesAllSales => currentUser.HasPermission(Permissions.Sales.ViewAll);

    public async Task<PagedResult<SaleRow>> ListAsync(SaleQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var sales = Visible();
        if (query.Status is { } status)
        {
            sales = sales.Where(s => s.Status == status);
        }

        if (query.From is { } from)
        {
            sales = sales.Where(s => s.BusinessDate >= from);
        }

        if (query.To is { } to)
        {
            sales = sales.Where(s => s.BusinessDate <= to);
        }

        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            var key = search.Any(char.IsLetter) ? null : ContactFormat.PhoneKey(search); // "INV-2026…" is not a phone number
            sales = sales.Where(s => s.InvoiceNumber.Contains(search)
                || (s.Customer != null && (s.Customer.FullName.Contains(search) || s.Customer.CustomerCode.Contains(search)
                    || (key != null && s.Customer.PhoneKey != null && s.Customer.PhoneKey.Contains(key)))));
        }

        var page = await sales.OrderByDescending(s => s.SaleAt).ThenByDescending(s => s.Id)
            .Select(s => new
            {
                s.Id, s.InvoiceNumber, s.SaleAt, CustomerName = s.Customer == null ? null : s.Customer.FullName,
                CustomerPhone = s.Customer == null ? null : s.Customer.Phone, Salesperson = s.Salesperson!.FullName,
                Quantity = s.Lines.Sum(l => l.Quantity), s.GrandTotal, s.PaidAmount, s.DueAmount, s.Status,
            })
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), cancellationToken).ConfigureAwait(false);
        return new PagedResult<SaleRow>(
            page.Items.Select(s => new SaleRow(s.Id, s.InvoiceNumber, calendar.ToLocalTime(s.SaleAt), s.CustomerName, s.CustomerPhone,
                s.Salesperson, s.Quantity, s.GrandTotal, s.PaidAmount, s.DueAmount, s.Status)).ToList(),
            page.Page, page.PageSize, page.TotalCount);
    }

    /// <summary>One invoice with its lines and payments, or null when it doesn't exist or the user may not see it.</summary>
    public async Task<SaleDetails?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var s = await Visible().Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id, x.InvoiceNumber, x.SaleAt, x.BusinessDate,
                Customer = x.Customer == null ? null : new SaleCustomer(x.Customer.Id, x.Customer.CustomerCode, x.Customer.FullName, x.Customer.Phone),
                Salesperson = x.Salesperson!.FullName, RegisterName = x.CashRegisterSession!.CashRegister!.Name, x.CashRegisterSessionId,
                x.Subtotal, x.LineDiscountTotal, x.InvoiceDiscount, x.TaxTotal, x.GrandTotal, x.PaidAmount, x.DueAmount, x.ChangeGiven,
                x.Status, x.DiscountApprovedById, x.Notes, x.CancelledAt, x.CancelledById, x.CancellationReason, x.Version,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (s is null)
        {
            return null;
        }

        var lines = await db.SaleLines.IgnoreQueryFilters().AsNoTracking().Where(l => l.SaleId == id).OrderBy(l => l.Id)
            .Select(l => new SaleLineDetails(l.Variant!.Product!.Name, l.Variant.Sku, l.Variant.Color!.Name, l.Variant.Size!.Name,
                l.Quantity, l.UnitPrice, l.LineDiscount, l.InvoiceDiscountShare, l.TaxAmount, l.LineTotal, l.QuantityReturned))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var payments = await db.PaymentAllocations.IgnoreQueryFilters().AsNoTracking().Where(a => a.SaleId == id)
            .OrderBy(a => a.Payment!.PaidAt).ThenBy(a => a.Id)
            .Select(a => new
            {
                a.Payment!.PaymentNumber, Method = a.Payment.PaymentMethod!.Name, a.Payment.PaymentMethod.IsCash, a.Amount,
                a.Payment.TransactionReference, a.Payment.PaidAt, a.Payment.Status, IsRefund = a.Payment.Direction == PaymentDirection.Outbound,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        string[] userIds = [.. new[] { s.DiscountApprovedById, s.CancelledById }.OfType<string>()];
        var names = await userNames.GetAsync(userIds, cancellationToken).ConfigureAwait(false);
        string? Name(string? userId) => userId is null ? null : names.GetValueOrDefault(userId);

        return new SaleDetails(
            s.Id, s.InvoiceNumber, calendar.ToLocalTime(s.SaleAt), s.BusinessDate, s.Customer, s.Salesperson, s.RegisterName,
            s.CashRegisterSessionId, s.Subtotal, s.LineDiscountTotal, s.InvoiceDiscount, s.TaxTotal, s.GrandTotal, s.PaidAmount,
            s.DueAmount, s.ChangeGiven, s.Status, Name(s.DiscountApprovedById), s.Notes,
            s.CancelledAt is { } cancelled ? calendar.ToLocalTime(cancelled) : null, Name(s.CancelledById), s.CancellationReason,
            lines,
            payments.Select(p => new SalePaymentDetails(p.PaymentNumber, p.Method, p.IsCash, p.Amount, p.TransactionReference,
                calendar.ToLocalTime(p.PaidAt), p.Status, p.IsRefund)).ToList(),
            s.Version);
    }

    /// <summary>
    /// The sales this user may see. Query filters are ignored on purpose: an invoice keeps showing the salesperson,
    /// customer and items it was made with even after they are removed (removed rows keep their names).
    /// </summary>
    private IQueryable<Sale> Visible()
    {
        var sales = db.Sales.IgnoreQueryFilters().AsNoTracking();
        if (currentUser.HasPermission(Permissions.Sales.ViewAll))
        {
            return sales;
        }

        return currentUser.HasPermission(Permissions.Sales.ViewOwn) && currentUser.EmployeeId is { } employeeId
            ? sales.Where(s => s.SalespersonId == employeeId)
            : sales.Where(_ => false);
    }
}
