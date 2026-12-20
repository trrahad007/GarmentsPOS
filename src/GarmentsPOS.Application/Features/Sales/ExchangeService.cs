using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Sales;

/// <summary>One item going out on an exchange: by SKU or barcode, and how many.</summary>
public sealed record ExchangeItem(string? Code, int Quantity);

public sealed record ExchangeRequest(
    Guid Key,
    int SaleId,
    IReadOnlyList<ReturnLineRequest> ReturnLines,
    string? Reason,
    IReadOnlyList<ExchangeItem> NewItems,
    IReadOnlyList<Tender> Tenders);

/// <summary>What an exchange comes to: the refund that becomes credit, the new items' total and what is left to pay.</summary>
public sealed record ExchangeQuote(decimal Credit, decimal DueReduced, decimal NewTotal, IReadOnlyList<PreviewLine> NewLines)
{
    public decimal ToPay => NewTotal - Credit;
}

public sealed record ExchangeDone(int ReturnId, string ReturnNumber, int SaleId, string InvoiceNumber, decimal Credit, decimal NewTotal, decimal Change);

/// <summary>
/// Exchanges (RET-03; BUSINESS_WORKFLOWS §3): goods come back from an invoice and new goods go out in the same visit, in
/// one transaction. The return is priced and completed by <see cref="SalesReturnService"/> (it must fall within the
/// return window and limit: anything needing a manager is done as a separate return), its refund is paid as
/// <b>exchange credit</b> (an internal payment method that moves no cash) and that credit pays for the new sale made by
/// <see cref="CheckoutService"/> at today's prices; the customer pays any difference. The new items must cost at least
/// the credit: a smaller exchange is a return with a refund. Both documents stay on record and point at each other.
/// </summary>
public sealed class ExchangeService(
    IApplicationDbContext db,
    SalesReturnService returns,
    CheckoutService checkout,
    ICurrentUser currentUser)
{
    public const string CreditMethodCode = "EXCHANGE";
    public const int MaxNewItems = 20;

    public async Task<Result<ExchangeQuote>> QuoteAsync(int saleId, IReadOnlyList<ReturnLineRequest> returnLines, IReadOnlyList<ExchangeItem> newItems, CancellationToken cancellationToken = default)
    {
        if (!CanExchange)
        {
            return Result<ExchangeQuote>.Fail("exchange.forbidden", "You can't do exchanges.");
        }

        var refund = await returns.QuoteRefundAsync(saleId, returnLines, cancellationToken).ConfigureAwait(false);
        if (refund.IsFailure)
        {
            return Result<ExchangeQuote>.Fail(refund.Errors[0]);
        }

        var lines = await ResolveAsync(newItems, cancellationToken).ConfigureAwait(false);
        if (lines.IsFailure)
        {
            return Result<ExchangeQuote>.Fail(lines.Errors[0]);
        }

        var preview = await checkout.PreviewAsync(lines.Value, null, cancellationToken).ConfigureAwait(false);
        if (preview.IsFailure)
        {
            return Result<ExchangeQuote>.Fail(preview.Errors[0]);
        }

        var (credit, dueReduced) = refund.Value;
        var quote = new ExchangeQuote(credit, dueReduced, preview.Value.Sale.GrandTotal, preview.Value.Lines);
        return quote.NewTotal < quote.Credit
            ? Result<ExchangeQuote>.Fail("exchange.smaller", $"The new items (৳{quote.NewTotal:N2}) cost less than the refund (৳{quote.Credit:N2}). Add items, or take this as a return with a refund.")
            : Result<ExchangeQuote>.Success(quote);
    }

    public async Task<Result<ExchangeDone>> ExchangeAsync(ExchangeRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var quote = await QuoteAsync(request.SaleId, request.ReturnLines, request.NewItems, cancellationToken).ConfigureAwait(false);
        if (quote.IsFailure)
        {
            return Result<ExchangeDone>.Fail(quote.Errors[0]);
        }

        var creditMethod = await db.PaymentMethods.AsNoTracking().Where(m => m.Code == CreditMethodCode && m.IsActive && m.IsInternal)
            .Select(m => (int?)m.Id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (creditMethod is null)
        {
            return Result<ExchangeDone>.Fail("exchange.setup", "Exchange credit isn't set up. Restart the application to add it.");
        }

        var newLines = (await ResolveAsync(request.NewItems, cancellationToken).ConfigureAwait(false)).Value;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var returned = await returns.CreateAsync(new SalesReturnRequest(request.SaleId, request.ReturnLines, request.Reason, creditMethod,
            null, ExchangeCredit: true), cancellationToken).ConfigureAwait(false);
        if (returned.IsFailure)
        {
            return Result<ExchangeDone>.Fail(returned.Errors[0]);
        }

        if (returned.Value.Status != SalesReturnStatus.Completed)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return Result<ExchangeDone>.Fail("exchange.approval", "This return needs a manager's approval (outside the return window or above the limit), so it can't be exchanged at the counter. Take it as a return first.");
        }

        var credit = returned.Value.MoneyRefund;
        var customer = await db.Sales.AsNoTracking().Where(s => s.Id == request.SaleId).Select(s => s.CustomerId).SingleAsync(cancellationToken).ConfigureAwait(false);
        var tenders = new List<Tender>();
        if (credit > 0m)
        {
            tenders.Add(new Tender(creditMethod.Value, credit));
        }

        tenders.AddRange(request.Tenders.Where(t => t.Amount > 0m));
        var sold = await checkout.CheckoutAsync(new CheckoutRequest(request.Key, newLines, tenders, null, customer,
            Notes: $"Exchange for {returned.Value.ReturnNumber}", AllowExchangeCredit: true), cancellationToken).ConfigureAwait(false);
        if (sold.IsFailure)
        {
            if (db.Database.CurrentTransaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            }

            return Result<ExchangeDone>.Fail(sold.Errors[0]);
        }

        var record = await db.SalesReturns.SingleAsync(r => r.Id == returned.Value.Id, cancellationToken).ConfigureAwait(false);
        record.ExchangeSaleId = sold.Value.SaleId;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result<ExchangeDone>.Success(new ExchangeDone(record.Id, record.ReturnNumber, sold.Value.SaleId, sold.Value.InvoiceNumber, credit,
            sold.Value.GrandTotal, sold.Value.Change));
    }

    private bool CanExchange => currentUser.HasPermission(Permissions.Sales.ReturnsCreate) && currentUser.HasPermission(Permissions.Sales.Pos);

    private async Task<Result<IReadOnlyList<CartLine>>> ResolveAsync(IReadOnlyList<ExchangeItem> items, CancellationToken cancellationToken)
    {
        var wanted = items.Where(i => !string.IsNullOrWhiteSpace(i.Code) || i.Quantity != 0)
            .Select(i => (Code: i.Code?.Trim() ?? string.Empty, i.Quantity)).ToList();
        if (wanted.Count == 0 || wanted.Count > MaxNewItems || wanted.Any(i => i.Code.Length == 0 || i.Quantity <= 0))
        {
            return Result<IReadOnlyList<CartLine>>.Fail("exchange.items", "Add the new items: a SKU or barcode and a quantity above 0 for each.");
        }

        var found = await VariantCodes.ResolveAsync(db, wanted.Select(i => i.Code).ToList(), cancellationToken).ConfigureAwait(false);
        if (found.IsFailure)
        {
            return Result<IReadOnlyList<CartLine>>.Fail("exchange.item", found.Errors[0].Message);
        }

        var lines = found.Value.Select((v, i) => (v.VariantId, wanted[i].Quantity)).GroupBy(l => l.VariantId)
            .Select(g => new CartLine(g.Key, g.Sum(l => l.Quantity))).ToList();
        return Result<IReadOnlyList<CartLine>>.Success(lines);
    }
}
