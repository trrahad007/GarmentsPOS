using GarmentsPOS.Domain.Purchasing;

namespace GarmentsPOS.Application.Features.Purchasing;

/// <summary>Something on a goods receipt that can go back: accepted goods still in stock, or goods rejected at receiving.</summary>
public sealed record ReturnableReceiptLine(
    int GoodsReceiptLineId,
    int? RejectionId,
    string ProductName,
    string Sku,
    string ColorName,
    string SizeName,
    decimal UnitCost,
    int Available,
    string? RejectionReason)
{
    public bool FromStock => RejectionId is null;
}

public sealed record ReturnableReceipt(
    int GoodsReceiptId,
    string GrnNumber,
    string SupplierName,
    string? SupplierInvoiceNumber,
    DateTime ReceivedAtLocal,
    IReadOnlyList<ReturnableReceiptLine> Lines);

/// <summary>One line of a purchase return request: which receipt line (and rejection, for rejected goods) and how many.</summary>
public sealed record PurchaseReturnLineRequest(int GoodsReceiptLineId, int Quantity, int? RejectionId = null);

public sealed record PurchaseReturnRequest(int GoodsReceiptId, IReadOnlyList<PurchaseReturnLineRequest> Lines, string? Reason);

public sealed record PurchaseReturnQuery(PurchaseReturnStatus? Status = null, int? Page = null, int? PageSize = null);

public sealed record PurchaseReturnRow(
    int Id,
    string ReturnNumber,
    DateTime RequestedAtLocal,
    string GrnNumber,
    string SupplierName,
    int Quantity,
    decimal CreditAmount,
    PurchaseReturnStatus Status);

public sealed record PurchaseReturnLineView(
    string ProductName,
    string Sku,
    string ColorName,
    string SizeName,
    int Quantity,
    decimal UnitCost,
    bool FromStock)
{
    public decimal Value => Quantity * UnitCost;
}

public sealed record PurchaseReturnDetails(
    int Id,
    string ReturnNumber,
    DateTime RequestedAtLocal,
    int GoodsReceiptId,
    string GrnNumber,
    int SupplierId,
    string SupplierName,
    string Reason,
    PurchaseReturnStatus Status,
    decimal CreditAmount,
    string? RequestedBy,
    string? ApprovedBy,
    DateTime? ApprovedAtLocal,
    string? RejectedBy,
    string? RejectionReason,
    DateTime? DispatchedAtLocal,
    string? DispatchReference,
    Guid Version,
    bool CanDecide,
    bool CanDispatch,
    IReadOnlyList<PurchaseReturnLineView> Lines)
{
    public int Quantity => Lines.Sum(l => l.Quantity);
}

public static class PurchaseReturnErrors
{
    public const string Forbidden = "purchasereturn.forbidden";
    public const string NotFound = "purchasereturn.not_found";
    public const string SelfApproval = "purchasereturn.self_approval";
}
