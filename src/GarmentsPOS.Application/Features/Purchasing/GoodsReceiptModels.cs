using GarmentsPOS.Domain.Purchasing;

namespace GarmentsPOS.Application.Features.Purchasing;

/// <summary>One order line as the receiving form shows it.</summary>
public sealed record ReceivableLine(
    int PurchaseOrderLineId,
    int VariantId,
    string Sku,
    string ProductName,
    string ColorName,
    string SizeName,
    string? Barcode,
    int QuantityOrdered,
    int QuantityReceived,
    decimal UnitCost)
{
    public int Outstanding => QuantityOrdered - QuantityReceived;
}

public sealed record RejectionReasonOption(int Id, string Name);

/// <summary>What the receiving form needs: the order, its outstanding lines and the rejection reasons.</summary>
public sealed record ReceivingForm(
    int PurchaseOrderId,
    string PoNumber,
    PurchaseOrderStatus Status,
    string SupplierName,
    string WarehouseName,
    Guid Version,
    IReadOnlyList<ReceivableLine> Lines,
    IReadOnlyList<RejectionReasonOption> Reasons)
{
    public bool CanReceive => PurchaseOrderStatuses.IsReceivable(Status) && Lines.Any(l => l.Outstanding > 0);
}

/// <summary>Accepted and rejected counts for one order line. Lines with both at 0 are ignored.</summary>
public sealed record GoodsReceiptLineInput(int PurchaseOrderLineId, int Accepted, int Rejected, int? RejectionReasonId = null, string? Notes = null);

public sealed class GoodsReceiptInput
{
    /// <summary>The order's version when the form was opened.</summary>
    public Guid Version { get; set; }

    public string? SupplierInvoiceNumber { get; set; }

    public string? Notes { get; set; }

    public IReadOnlyList<GoodsReceiptLineInput> Lines { get; set; } = [];
}

/// <summary>List filter. <see cref="From"/> and <see cref="To"/> are business dates received (inclusive, Dhaka); either may be left out.</summary>
public sealed record GoodsReceiptQuery(string? Search = null, int? SupplierId = null, int? Page = null, int? PageSize = null,
    DateOnly? From = null, DateOnly? To = null);

public sealed record GoodsReceiptRow(
    int Id,
    string GrnNumber,
    DateTime ReceivedAtLocal,
    int PurchaseOrderId,
    string PoNumber,
    string SupplierName,
    string WarehouseName,
    string? SupplierInvoiceNumber,
    int UnitsAccepted,
    int UnitsRejected,
    decimal AcceptedTotal);

public sealed record GoodsReceiptLineView(
    string Sku,
    string ProductName,
    string ColorName,
    string SizeName,
    int QuantityReceived,
    int QuantityAccepted,
    int QuantityRejected,
    string? RejectionReason,
    decimal UnitCost,
    decimal AcceptedValue,
    string? InspectionNotes);

public sealed record GoodsReceiptDetails(
    int Id,
    string GrnNumber,
    int PurchaseOrderId,
    string PoNumber,
    string SupplierName,
    string SupplierCode,
    string WarehouseName,
    string? SupplierInvoiceNumber,
    DateTime ReceivedAtLocal,
    string? ReceivedBy,
    string? Notes,
    decimal AcceptedTotal,
    IReadOnlyList<GoodsReceiptLineView> Lines,
    decimal PaidAmount = 0m,
    int SupplierId = 0,
    decimal ReturnedAmount = 0m)
{
    public decimal Outstanding => Math.Max(0m, AcceptedTotal - ReturnedAmount - PaidAmount);

    public int UnitsReceived => Lines.Sum(l => l.QuantityReceived);

    public int UnitsAccepted => Lines.Sum(l => l.QuantityAccepted);

    public int UnitsRejected => Lines.Sum(l => l.QuantityRejected);
}
