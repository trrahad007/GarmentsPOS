using GarmentsPOS.Domain.Purchasing;

namespace GarmentsPOS.Application.Features.SupplierPortal;

/// <summary>The supplier's balance with the shop: what was accepted, returned and paid, and what is still owed to them.</summary>
public sealed record SupplierBalance(decimal Accepted, decimal Returned, decimal Paid)
{
    /// <summary>Owed to the supplier (never below zero); a credit is shown separately.</summary>
    public decimal Owed => Math.Max(0m, Accepted - Returned - Paid);

    /// <summary>What the supplier owes back after returns on receipts already paid.</summary>
    public decimal Credit => Math.Max(0m, Returned + Paid - Accepted);
}

public sealed record SupplierReceiptRow(int Id, string GrnNumber, DateOnly ReceivedOn, string? InvoiceNumber, string PoNumber, decimal Accepted, decimal Returned, decimal Paid)
{
    public decimal Outstanding => Math.Max(0m, Accepted - Returned - Paid);
}

public sealed record SupplierReceiptLine(string Sku, string ProductName, string ColorName, string SizeName, int Accepted, int Rejected, string? RejectionReason, decimal UnitCost)
{
    public decimal Value => decimal.Round(Accepted * UnitCost, 2, MidpointRounding.AwayFromZero);
}

public sealed record SupplierReceiptDetails(SupplierReceiptRow Receipt, IReadOnlyList<SupplierReceiptLine> Lines);

/// <summary>A payment the shop made to the supplier (voided payments are left out).</summary>
public sealed record SupplierPaymentRow(string PaymentNumber, DateOnly PaidOn, string Method, string? Reference, decimal Amount, IReadOnlyList<string> Receipts);

/// <summary>Goods the shop sent back, once approved (requests still being decided are internal).</summary>
public sealed record SupplierReturnRow(string ReturnNumber, DateOnly ApprovedOn, string GrnNumber, PurchaseReturnStatus Status, int Items, decimal Credit, string? DispatchReference, string Reason);

public sealed record SupplierAccountView(SupplierBalance Balance, IReadOnlyList<SupplierReceiptRow> Receipts, IReadOnlyList<SupplierPaymentRow> Payments, IReadOnlyList<SupplierReturnRow> Returns);
