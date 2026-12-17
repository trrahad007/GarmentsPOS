using GarmentsPOS.Domain.Finance;

namespace GarmentsPOS.Application.Features.Finance;

/// <summary>A completed sale that still has something due.</summary>
public sealed record OpenInvoice(int SaleId, string InvoiceNumber, DateTime SaleAtLocal, decimal GrandTotal, decimal PaidAmount, decimal DueAmount);

/// <summary>A payment received from the customer (newest first on the account page).</summary>
public sealed record ReceivedPayment(int PaymentId, string PaymentNumber, DateTime PaidAtLocal, string Method, decimal Amount, PaymentStatus Status);

/// <summary>What a customer owes right now: their unpaid invoices, oldest first, and the latest payments received.</summary>
public sealed record CustomerAccount(
    int CustomerId,
    string Code,
    string Name,
    string? Phone,
    bool IsActive,
    decimal CreditLimit,
    IReadOnlyList<OpenInvoice> OpenInvoices,
    IReadOnlyList<ReceivedPayment> RecentPayments)
{
    public decimal TotalDue => OpenInvoices.Sum(i => i.DueAmount);

    /// <summary>How much more the customer may buy on credit (never below 0).</summary>
    public decimal AvailableCredit => Math.Max(0m, CreditLimit - TotalDue);
}

/// <summary>
/// Money received against a customer's dues. Without <see cref="SaleId"/> it settles the oldest invoices first;
/// with it, only that invoice.
/// </summary>
public sealed record DueCollectionRequest(int PaymentMethodId, decimal Amount, string? Reference = null, string? Notes = null, int? SaleId = null);

public sealed record DueCollected(int PaymentId, string PaymentNumber, IReadOnlyList<(string InvoiceNumber, decimal Amount)> Settled);

public enum StatementEntryKind
{
    Sale,
    Payment,
    Cancellation,
    Refund,
    Return,
}

/// <summary>One line of a customer statement. Debits raise what the customer owes, credits lower it.</summary>
public sealed record StatementEntry(
    DateTime AtLocal,
    StatementEntryKind Kind,
    string Document,
    string Description,
    decimal Debit,
    decimal Credit,
    decimal Balance,
    int? SaleId);

public sealed record CustomerStatement(
    int CustomerId,
    string Code,
    string Name,
    string? Phone,
    DateOnly? From,
    DateOnly To,
    decimal OpeningBalance,
    IReadOnlyList<StatementEntry> Entries)
{
    public decimal TotalDebit => Entries.Sum(e => e.Debit);

    public decimal TotalCredit => Entries.Sum(e => e.Credit);

    public decimal ClosingBalance => OpeningBalance + TotalDebit - TotalCredit;
}

/// <summary>A printable money receipt for a due collection.</summary>
public sealed record DueReceipt(
    int PaymentId,
    string PaymentNumber,
    DateTime PaidAtLocal,
    string Method,
    string? Reference,
    decimal Amount,
    PaymentStatus Status,
    string? ReceivedBy,
    string CustomerCode,
    string CustomerName,
    string? CustomerPhone,
    IReadOnlyList<(string InvoiceNumber, decimal Amount)> Settled,
    decimal DueNow);
