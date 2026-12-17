using GarmentsPOS.Domain.Finance;
using GarmentsPOS.Domain.Sales;

namespace GarmentsPOS.Application.Features.Sales;

/// <summary>Filters for the invoice list. <see cref="Search"/> matches the invoice number, customer name, code or mobile number.</summary>
public sealed record SaleQuery(string? Search = null, SaleStatus? Status = null, DateOnly? From = null, DateOnly? To = null, int? Page = null, int? PageSize = null);

public sealed record SaleRow(
    int Id,
    string InvoiceNumber,
    DateTime SaleAtLocal,
    string? CustomerName,
    string? CustomerPhone,
    string? Salesperson,
    int Quantity,
    decimal GrandTotal,
    decimal PaidAmount,
    decimal DueAmount,
    SaleStatus Status);

public sealed record SaleLineDetails(
    string ProductName,
    string Sku,
    string ColorName,
    string SizeName,
    int Quantity,
    decimal UnitPrice,
    decimal LineDiscount,
    decimal InvoiceDiscountShare,
    decimal TaxAmount,
    decimal LineTotal,
    int QuantityReturned);

public sealed record SalePaymentDetails(
    string PaymentNumber,
    string Method,
    bool IsCash,
    decimal Amount,
    string? Reference,
    DateTime PaidAtLocal,
    PaymentStatus Status,
    bool IsRefund = false);

public sealed record SaleCustomer(int Id, string Code, string Name, string? Phone);

public sealed record SaleDetails(
    int Id,
    string InvoiceNumber,
    DateTime SaleAtLocal,
    DateOnly BusinessDate,
    SaleCustomer? Customer,
    string? Salesperson,
    string RegisterName,
    int CashRegisterSessionId,
    decimal Subtotal,
    decimal LineDiscountTotal,
    decimal InvoiceDiscount,
    decimal TaxTotal,
    decimal GrandTotal,
    decimal PaidAmount,
    decimal DueAmount,
    decimal ChangeGiven,
    SaleStatus Status,
    string? DiscountApprovedBy,
    string? Notes,
    DateTime? CancelledAtLocal,
    string? CancelledBy,
    string? CancellationReason,
    IReadOnlyList<SaleLineDetails> Lines,
    IReadOnlyList<SalePaymentDetails> Payments,
    Guid Version = default)
{
    public int Quantity => Lines.Sum(l => l.Quantity);

    /// <summary>All discounts given: line discounts plus the invoice discount.</summary>
    public decimal DiscountTotal => LineDiscountTotal + InvoiceDiscount;

    /// <summary>Cash handed over at the till: the cash kept plus the change given back.</summary>
    public decimal CashTendered => Payments.Where(p => p.IsCash && !p.IsRefund && p.Status == PaymentStatus.Posted).Sum(p => p.Amount) + ChangeGiven;

    /// <summary>Money paid back to the customer (a cancelled sale's refunds).</summary>
    public decimal Refunded => Payments.Where(p => p.IsRefund && p.Status == PaymentStatus.Posted).Sum(p => p.Amount);
}
