using GarmentsPOS.Domain.Finance;

namespace GarmentsPOS.Application.Features.Finance;

/// <summary>A goods receipt the shop still owes money on.</summary>
public sealed record OpenReceipt(int GoodsReceiptId, string GrnNumber, string? SupplierInvoiceNumber, DateTime ReceivedAtLocal, decimal AcceptedTotal, decimal PaidAmount, decimal ReturnedAmount = 0m)
{
    /// <summary>Accepted − returned − paid (negative when more was returned than is still owed: a credit).</summary>
    public decimal Outstanding => AcceptedTotal - ReturnedAmount - PaidAmount;
}

/// <summary>A payment made to the supplier (newest first on the account panel).</summary>
public sealed record MadePayment(int PaymentId, string PaymentNumber, DateTime PaidAtLocal, string Method, decimal Amount, PaymentStatus Status);

/// <summary>What the shop owes a supplier: unpaid receipts oldest first, and the latest payments made.</summary>
public sealed record SupplierAccount(
    int SupplierId,
    string Code,
    string Name,
    IReadOnlyList<OpenReceipt> OpenReceipts,
    IReadOnlyList<MadePayment> RecentPayments,
    decimal Credit = 0m)
{
    /// <summary>Owed on receipts, less any credit from purchase returns on receipts already paid.</summary>
    public decimal TotalPayable => Math.Max(0m, OpenReceipts.Sum(r => r.Outstanding) - Credit);

    /// <summary>Credit not yet used against what is owed (the supplier owes the shop this much).</summary>
    public decimal UnusedCredit => Math.Max(0m, Credit - OpenReceipts.Sum(r => r.Outstanding));
}

/// <summary>Money paid to a supplier. Without <see cref="GoodsReceiptId"/> it settles the oldest receipts first.</summary>
public sealed record SupplierPaymentRequest(int PaymentMethodId, decimal Amount, string? Reference = null, string? Notes = null, int? GoodsReceiptId = null);

public sealed record SupplierPaid(int PaymentId, string PaymentNumber, bool ThroughRegister, IReadOnlyList<(string GrnNumber, decimal Amount)> Settled);

public enum SupplierStatementEntryKind
{
    GoodsReceived,
    Payment,
    Refund,
    Return,
}

/// <summary>One line of a supplier statement. Goods received raise what the shop owes; payments lower it.</summary>
public sealed record SupplierStatementEntry(
    DateTime AtLocal,
    SupplierStatementEntryKind Kind,
    string Document,
    string Description,
    decimal Owed,
    decimal Paid,
    decimal Balance,
    int? GoodsReceiptId);

public sealed record SupplierStatement(
    int SupplierId,
    string Code,
    string Name,
    DateOnly? From,
    DateOnly To,
    decimal OpeningBalance,
    IReadOnlyList<SupplierStatementEntry> Entries)
{
    public decimal TotalOwed => Entries.Sum(e => e.Owed);

    public decimal TotalPaid => Entries.Sum(e => e.Paid);

    public decimal ClosingBalance => OpeningBalance + TotalOwed - TotalPaid;
}

/// <summary>A printable payment voucher for a payment made to a supplier.</summary>
public sealed record SupplierPaymentVoucher(
    int PaymentId,
    string PaymentNumber,
    DateTime PaidAtLocal,
    string Method,
    string? Reference,
    decimal Amount,
    PaymentStatus Status,
    string? PaidBy,
    string? Notes,
    string SupplierCode,
    string SupplierName,
    IReadOnlyList<(string GrnNumber, string? SupplierInvoiceNumber, decimal Amount)> Settled,
    decimal PayableNow);

public static class SupplierPaymentErrors
{
    public const string Forbidden = "supplierpay.forbidden";
    public const string NotFound = "supplierpay.not_found";
    public const string NothingOwed = "supplierpay.nothing_owed";
    public const string TooMuch = "supplierpay.too_much";
    public const string NotEnoughCash = "supplierpay.cash";
}
