using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Numbering;
using GarmentsPOS.Application.Common.Results;
using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Features.Finance;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Sales;

/// <summary>
/// Checkout (POS-04; docs/BUSINESS_WORKFLOWS.md §2 "Checkout transaction"). The POS sends variants, quantities,
/// requested discounts, the customer and the tenders; everything about money is worked out here from current prices
/// with <see cref="PricingCalculator"/>. One transaction numbers the invoice, saves the sale and its lines (with the
/// cost at the moment of sale), takes the stock out of the register's warehouse through <see cref="StockService"/>,
/// and posts the payments through <see cref="PaymentService"/>; if anything fails, nothing is kept. A repeated submit
/// with the same idempotency key returns the first sale.
/// </summary>
public sealed class CheckoutService(
    IApplicationDbContext db,
    StockService stock,
    PaymentService payments,
    IDocumentNumberGenerator numbers,
    ICurrentUser currentUser,
    IClock clock,
    IBusinessCalendar calendar,
    AppSettings settings,
    IManagerApproval managerApproval)
{
    /// <summary>Prices a cart for the POS screen: the same calculation checkout uses, with stock in the register's warehouse.</summary>
    public async Task<Result<CartPreview>> PreviewAsync(IReadOnlyList<CartLine> lines, Discount? invoiceDiscount, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var session = await MySessionAsync(cancellationToken).ConfigureAwait(false);
        if (session is null)
        {
            return Result<CartPreview>.Fail(CheckoutErrors.NoRegister, "Open a register before selling.");
        }

        var (variants, error) = await LoadVariantsAsync(lines, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return Result<CartPreview>.Fail(error);
        }

        var priced = PricingCalculator.Calculate(ToPricing(lines, variants!), invoiceDiscount, await settings.GetPricingPolicyAsync(cancellationToken).ConfigureAwait(false));
        if (priced.IsFailure)
        {
            return Result<CartPreview>.Fail(priced.Errors[0]);
        }

        var ids = lines.Select(l => l.VariantId).ToList();
        var onHand = await db.StockBalances.AsNoTracking().Where(b => b.WarehouseId == session.WarehouseId && ids.Contains(b.VariantId))
            .ToDictionaryAsync(b => b.VariantId, b => b.QuantityOnHand, cancellationToken).ConfigureAwait(false);
        return Result<CartPreview>.Success(new CartPreview(
            priced.Value,
            priced.Value.Lines.Select(p =>
            {
                var v = variants![p.VariantId];
                return new PreviewLine(p, v.Sku, v.ProductName, v.ColorName, v.SizeName, onHand.GetValueOrDefault(p.VariantId));
            }).ToList(),
            currentUser.HasPermission(Permissions.Sales.DiscountOverride)));
    }

    public async Task<Result<CheckoutResult>> CheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.IdempotencyKey == Guid.Empty)
        {
            return Fail("sale.key", "The sale has no checkout key. Reload the POS and try again.");
        }

        if (await RepeatAsync(request.IdempotencyKey, cancellationToken).ConfigureAwait(false) is { } repeat)
        {
            return repeat;
        }

        // 1. The cashier's own open register decides the warehouse.
        var session = await MySessionAsync(cancellationToken).ConfigureAwait(false);
        if (session is null)
        {
            return Fail(CheckoutErrors.NoRegister, "Open a register before selling.");
        }

        if (request.Lines.GroupBy(l => l.VariantId).Any(g => g.Count() > 1))
        {
            return Fail("sale.lines", "An item is in the cart twice. Change its quantity instead.");
        }

        // 2. Current prices and costs, then the money.
        var (variants, variantError) = await LoadVariantsAsync(request.Lines, cancellationToken).ConfigureAwait(false);
        if (variantError is not null)
        {
            return Result<CheckoutResult>.Fail(variantError);
        }

        var policy = await settings.GetPricingPolicyAsync(cancellationToken).ConfigureAwait(false);
        var priced = PricingCalculator.Calculate(ToPricing(request.Lines, variants!), request.InvoiceDiscount, policy);
        if (priced.IsFailure)
        {
            return Result<CheckoutResult>.Fail(priced.Errors[0]);
        }

        var sale = priced.Value;

        // 3. Discounts above the cashier's limit need a manager: themselves, or one who types their password in.
        string? discountApprovedBy = null;
        if (sale.RequiresDiscountOverride)
        {
            if (currentUser.HasPermission(Permissions.Sales.DiscountOverride))
            {
                discountApprovedBy = currentUser.UserId;
            }
            else if (request.Override is { } manager
                && await managerApproval.VerifyAsync(manager.Login, manager.Password, Permissions.Sales.DiscountOverride, cancellationToken).ConfigureAwait(false) is { } approver)
            {
                discountApprovedBy = approver;
            }
            else
            {
                return Fail(CheckoutErrors.Override, request.Override is null
                    ? $"Discounts above {policy.MaxDiscountPercent:0.##}% need a manager's approval."
                    : "The manager's login or password is wrong, or they can't approve discounts.");
            }
        }

        // 4. Tenders: card and mobile money can't exceed the total; cash over the total is change.
        if (await TenderErrorAsync(request.Tenders, sale.GrandTotal, request.AllowExchangeCredit, cancellationToken).ConfigureAwait(false) is { } tenderError)
        {
            return Result<CheckoutResult>.Fail(tenderError);
        }

        var methods = await db.PaymentMethods.AsNoTracking().Where(m => request.Tenders.Select(t => t.PaymentMethodId).Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, m => m.IsCash, cancellationToken).ConfigureAwait(false);
        var tendered = request.Tenders.Sum(t => t.Amount);
        var change = Math.Max(0m, tendered - sale.GrandTotal);
        var paid = tendered - change;
        var due = sale.GrandTotal - paid;

        // 5. A due needs a registered customer within their credit limit.
        if (await CustomerErrorAsync(request.CustomerId, due, cancellationToken).ConfigureAwait(false) is { } customerError)
        {
            return Result<CheckoutResult>.Fail(customerError);
        }

        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        if (notes is { Length: > Sale.NotesLength })
        {
            return Fail("sale.notes", $"Use {Sale.NotesLength} characters or fewer for the notes.");
        }

        // 6. One transaction for the invoice, the stock and the money.
        // Joins the caller's transaction (an exchange) when there is one; otherwise owns its own.
        var ownTransaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false)
            : null;
        await using var transactionScope = ownTransaction;
        var transaction = db.Database.CurrentTransaction!;
        var record = new Sale
        {
            InvoiceNumber = await numbers.NextAsync(DocumentType.Invoice, cancellationToken).ConfigureAwait(false),
            CustomerId = request.CustomerId,
            SalespersonId = session.EmployeeId,
            CashRegisterSessionId = session.Id,
            WarehouseId = session.WarehouseId,
            SaleAt = clock.UtcNow,
            BusinessDate = calendar.Today,
            Subtotal = sale.Subtotal,
            LineDiscountTotal = sale.LineDiscountTotal,
            InvoiceDiscount = sale.InvoiceDiscount,
            TaxTotal = sale.TaxTotal,
            GrandTotal = sale.GrandTotal,
            DueAmount = sale.GrandTotal,
            ChangeGiven = change,
            DiscountApprovedById = discountApprovedBy,
            IdempotencyKey = request.IdempotencyKey,
            Notes = notes,
        };
        foreach (var line in sale.Lines)
        {
            record.Lines.Add(new SaleLine
            {
                VariantId = line.VariantId, Quantity = line.Quantity, UnitPrice = line.UnitPrice, LineDiscount = line.LineDiscount,
                InvoiceDiscountShare = line.InvoiceDiscountShare, TaxAmount = line.TaxAmount, LineTotal = line.LineTotal,
                NetUnitPrice = line.NetUnitPrice, UnitCost = variants![line.VariantId].AverageCost,
            });
        }

        db.Sales.Add(record);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // The same checkout may have been submitted twice at once, with the other request saving first.
            if (ownTransaction is null)
            {
                throw;
            }

            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            db.Sales.Remove(record); // an added, unsaved row: this only stops tracking it
            if (!await KeyUsedElsewhereAsync(request.IdempotencyKey, cancellationToken).ConfigureAwait(false))
            {
                throw;
            }

            return await RepeatAsync(request.IdempotencyKey, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The checkout key was taken but its sale can't be found.");
        }

        foreach (var line in record.Lines.OrderBy(l => l.VariantId))
        {
            var moved = await stock.DecreaseAsync(new StockMovement(line.VariantId, record.WarehouseId, line.Quantity, StockTransactionType.Sale,
                StockSourceType.Sale, record.Id, line.Id, line.UnitCost, record.InvoiceNumber), cancellationToken).ConfigureAwait(false);
            if (moved.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                var sku = variants![line.VariantId].Sku;
                return moved.Errors[0].Code == StockErrors.Insufficient
                    ? Fail(CheckoutErrors.Insufficient, $"Not enough {sku} in stock to sell {line.Quantity}. Change the quantity and try again.")
                    : Result<CheckoutResult>.Fail(moved.Errors[0]);
            }
        }

        // Cash pays what's left after the other tenders; the change comes out of the cash.
        var cashLeftToApply = Math.Max(0m, sale.GrandTotal - request.Tenders.Where(t => !methods[t.PaymentMethodId]).Sum(t => t.Amount));
        foreach (var tender in request.Tenders)
        {
            var amount = methods[tender.PaymentMethodId] ? Math.Min(tender.Amount, cashLeftToApply) : tender.Amount;
            if (methods[tender.PaymentMethodId])
            {
                cashLeftToApply -= amount;
            }

            if (amount <= 0m)
            {
                continue;
            }

            var posted = await payments.PostAsync(new PaymentRequest(PaymentDirection.Inbound, tender.PaymentMethodId, amount,
                [new AllocationRequest(AllocationTarget.Sale, record.Id, amount)], tender.Reference, request.CustomerId, null, session.Id,
                AllowInternalMethod: request.AllowExchangeCredit), cancellationToken).ConfigureAwait(false);
            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return Result<CheckoutResult>.Fail(posted.Errors[0]);
            }
        }

        if (ownTransaction is not null)
        {
            await ownTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        return Result<CheckoutResult>.Success(new CheckoutResult(record.Id, record.InvoiceNumber, record.GrandTotal, record.PaidAmount, record.DueAmount, change, false));
    }

    private sealed record SessionInfo(int Id, int EmployeeId, int WarehouseId);

    private sealed record VariantInfo(string Sku, string ProductName, string ColorName, string SizeName, decimal SellingPrice, decimal AverageCost);

    private async Task<SessionInfo?> MySessionAsync(CancellationToken cancellationToken) =>
        currentUser.EmployeeId is not { } employeeId
            ? null
            : await db.CashRegisterSessions.AsNoTracking()
                .Where(s => s.OpenedByEmployeeId == employeeId && s.Status == CashRegisterSessionStatus.Open)
                .Select(s => new SessionInfo(s.Id, s.OpenedByEmployeeId, s.CashRegister!.WarehouseId))
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    private async Task<(Dictionary<int, VariantInfo>? Variants, Error? Error)> LoadVariantsAsync(IReadOnlyList<CartLine> lines, CancellationToken cancellationToken)
    {
        if (lines.Count == 0)
        {
            return (null, new Error("pricing.empty", "Add at least one item."));
        }

        var ids = lines.Select(l => l.VariantId).Distinct().ToList();
        var found = await db.ProductVariants.AsNoTracking().Where(v => ids.Contains(v.Id))
            .Select(v => new
            {
                v.Id, v.Sku, ProductName = v.Product!.Name, ColorName = v.Color!.Name, SizeName = v.Size!.Name,
                v.SellingPrice, v.AverageCost, Active = v.IsActive && v.Product.IsActive,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (found.Count != ids.Count)
        {
            return (null, new Error("sale.item", "Some items no longer exist. Remove them from the cart."));
        }

        if (found.FirstOrDefault(v => !v.Active) is { } inactive)
        {
            return (null, new Error("sale.item", $"{inactive.Sku} is no longer for sale. Remove it from the cart."));
        }

        return (found.ToDictionary(v => v.Id, v => new VariantInfo(v.Sku, v.ProductName, v.ColorName, v.SizeName, v.SellingPrice, v.AverageCost)), null);
    }

    private static List<PricingLine> ToPricing(IReadOnlyList<CartLine> lines, Dictionary<int, VariantInfo> variants) =>
        lines.Select(l => new PricingLine(l.VariantId, l.Quantity, variants[l.VariantId].SellingPrice, l.LineDiscount)).ToList();

    private async Task<Error?> TenderErrorAsync(IReadOnlyList<Tender> tenders, decimal total, bool allowInternal, CancellationToken cancellationToken)
    {
        if (tenders.Any(t => t.Amount <= 0m || decimal.Round(t.Amount, 2) != t.Amount))
        {
            return new Error("sale.tender", "Each amount paid must be above ৳0, in taka and paisa.");
        }

        var ids = tenders.Select(t => t.PaymentMethodId).Distinct().ToList();
        var methods = await db.PaymentMethods.AsNoTracking().Where(m => ids.Contains(m.Id) && m.IsActive && (allowInternal || !m.IsInternal))
            .ToDictionaryAsync(m => m.Id, cancellationToken).ConfigureAwait(false);
        if (methods.Count != ids.Count)
        {
            return new Error("sale.tender", "Choose active payment methods.");
        }

        if (tenders.FirstOrDefault(t => methods[t.PaymentMethodId].RequiresReference && string.IsNullOrWhiteSpace(t.Reference)) is { } missing)
        {
            return new Error("sale.tender", $"Enter the {methods[missing.PaymentMethodId].Name} reference (slip number or transaction ID).");
        }

        var nonCash = tenders.Where(t => !methods[t.PaymentMethodId].IsCash).Sum(t => t.Amount);
        return nonCash > total
            ? new Error("sale.tender", $"Card and mobile payments (৳{nonCash:N2}) can't be more than the total (৳{total:N2}). Only cash gives change.")
            : null;
    }

    private async Task<Error?> CustomerErrorAsync(int? customerId, decimal due, CancellationToken cancellationToken)
    {
        if (customerId is not { } id)
        {
            return due > 0m ? new Error("sale.due", $"৳{due:N2} is still to pay. Take full payment, or choose a registered customer to give credit.") : null;
        }

        var customer = await db.Customers.AsNoTracking().Where(c => c.Id == id)
            .Select(c => new { c.FullName, c.IsActive, c.CreditLimit }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (customer is not { IsActive: true })
        {
            return new Error("sale.customer", "Choose an active customer, or sell as walk-in.");
        }

        if (due == 0m)
        {
            return null;
        }

        // Summed in memory: SQLite can't SUM decimals.
        var owed = (await db.Sales.AsNoTracking().Where(s => s.CustomerId == id && s.Status == SaleStatus.Completed && s.DueAmount > 0m)
            .Select(s => s.DueAmount).ToListAsync(cancellationToken).ConfigureAwait(false)).Sum();
        return owed + due > customer.CreditLimit
            ? new Error("sale.credit_limit", customer.CreditLimit == 0m
                ? $"{customer.FullName} has no credit limit, so they must pay in full."
                : $"{customer.FullName} already owes ৳{owed:N2}; with ৳{due:N2} more they'd pass their ৳{customer.CreditLimit:N2} limit.")
            : null;
    }

    private Task<bool> KeyUsedElsewhereAsync(Guid key, CancellationToken cancellationToken) =>
        db.Sales.AsNoTracking().AnyAsync(s => s.IdempotencyKey == key, cancellationToken);

    /// <summary>The sale already made with this key (same salesperson), as a successful result; null if none.</summary>
    private async Task<Result<CheckoutResult>?> RepeatAsync(Guid key, CancellationToken cancellationToken)
    {
        var existing = await db.Sales.AsNoTracking().Where(s => s.IdempotencyKey == key)
            .Select(s => new { s.Id, s.InvoiceNumber, s.GrandTotal, s.PaidAmount, s.DueAmount, s.ChangeGiven, s.SalespersonId })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return null;
        }

        return existing.SalespersonId == currentUser.EmployeeId
            ? Result<CheckoutResult>.Success(new CheckoutResult(existing.Id, existing.InvoiceNumber, existing.GrandTotal, existing.PaidAmount, existing.DueAmount, existing.ChangeGiven, true))
            : Fail("sale.key", "This checkout key belongs to another sale. Reload the POS and try again.");
    }

    private static Result<CheckoutResult> Fail(string code, string message) => Result<CheckoutResult>.Fail(code, message);
}
