using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Sales;

namespace GarmentsPOS.Application.Features.Sales;

/// <summary>A sale line as the return form sees it: what was sold, what is already back or waiting, and the refund per unit.</summary>
public sealed record ReturnableLine(
    int SaleLineId,
    string ProductName,
    string Sku,
    string ColorName,
    string SizeName,
    int Sold,
    int Returned,
    int Pending,
    decimal NetUnitPrice)
{
    public int Returnable => Sold - Returned - Pending;
}

public sealed record ReturnableSale(
    int SaleId,
    string InvoiceNumber,
    DateTime SaleAtLocal,
    DateOnly BusinessDate,
    string? CustomerName,
    decimal GrandTotal,
    decimal PaidAmount,
    decimal DueAmount,
    SaleStatus Status,
    IReadOnlyList<ReturnableLine> Lines,
    bool WithinWindow,
    decimal AutoApproveLimit)
{
    public bool CanReturn => Status == SaleStatus.Completed && Lines.Any(l => l.Returnable > 0);
}

public sealed record ReturnLineRequest(int SaleLineId, int Quantity, ReturnCondition Condition, int? RejectionReasonId = null);

/// <summary>
/// A return to record. The refund is computed on the server; the request only says which lines, how many, in what
/// condition, why, and how any money is paid back.
/// </summary>
public sealed record SalesReturnRequest(
    int SaleId,
    IReadOnlyList<ReturnLineRequest> Lines,
    string? Reason,
    int? RefundPaymentMethodId = null,
    string? RefundReference = null,
    bool ExchangeCredit = false);

public sealed record SalesReturnCreated(int Id, string ReturnNumber, SalesReturnStatus Status, decimal RefundTotal, decimal MoneyRefund);

public sealed record SalesReturnQuery(SalesReturnStatus? Status = null, int? Page = null, int? PageSize = null);

public sealed record SalesReturnRow(
    int Id,
    string ReturnNumber,
    DateTime ReturnAtLocal,
    string InvoiceNumber,
    string? CustomerName,
    int Quantity,
    decimal RefundTotal,
    SalesReturnStatus Status,
    string? ProcessedBy);

public sealed record SalesReturnLineDetails(
    string ProductName,
    string Sku,
    string ColorName,
    string SizeName,
    int Quantity,
    ReturnCondition Condition,
    string? DamageReason,
    decimal RefundAmount);

public sealed record SalesReturnPayment(string PaymentNumber, string Method, bool IsCash, decimal Amount, string? Reference, PaymentStatus Status);

public sealed record SalesReturnDetails(
    int Id,
    string ReturnNumber,
    DateTime ReturnAtLocal,
    int SaleId,
    string InvoiceNumber,
    int? CustomerId,
    string? CustomerName,
    string? CustomerPhone,
    string Reason,
    SalesReturnStatus Status,
    decimal RefundTotal,
    decimal DueReduced,
    decimal MoneyRefund,
    string? RefundMethod,
    string? ProcessedBy,
    string? ApprovedBy,
    DateTime? ApprovedAtLocal,
    string? RejectedBy,
    string? RejectionReason,
    bool CanDecide,
    Guid Version,
    IReadOnlyList<SalesReturnLineDetails> Lines,
    IReadOnlyList<SalesReturnPayment> Payments)
{
    public int Quantity => Lines.Sum(l => l.Quantity);
}

public static class SalesReturnErrors
{
    public const string Forbidden = "return.forbidden";
    public const string NotFound = "return.not_found";
    public const string NoRegister = "return.no_register";
    public const string SelfApproval = "return.self_approval";
}
