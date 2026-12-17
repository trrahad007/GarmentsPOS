using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Purchasing;
using GarmentsPOS.Domain.Purchasing;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GarmentsPOS.Web.Areas.Purchasing.ViewModels;

public sealed record PurchaseReturnListViewModel(PagedResult<PurchaseReturnRow> Rows, PurchaseReturnQuery Query)
{
    public bool IsFiltered => Query.Status is not null;
}

/// <summary>One posted line: the receipt line, the rejection for rejected goods (empty for goods in stock), and the quantity.</summary>
public sealed class PurchaseReturnLineInput
{
    public int GoodsReceiptLineId { get; set; }

    public int? RejectionId { get; set; }

    public int Quantity { get; set; }
}

public sealed class PurchaseReturnFormViewModel
{
    [BindNever]
    public ReturnableReceipt? Receipt { get; set; }

    public List<PurchaseReturnLineInput> Lines { get; set; } = [];

    public string? Reason { get; set; }

    [BindNever]
    public List<string> Errors { get; } = [];

    public int QuantityFor(ReturnableReceiptLine line) =>
        Lines.FirstOrDefault(l => l.GoodsReceiptLineId == line.GoodsReceiptLineId && l.RejectionId == line.RejectionId)?.Quantity ?? 0;

    public PurchaseReturnRequest ToRequest(int goodsReceiptId) =>
        new(goodsReceiptId, Lines.Select(l => new PurchaseReturnLineRequest(l.GoodsReceiptLineId, l.Quantity, l.RejectionId)).ToList(), Reason);
}

public sealed class PurchaseReturnDetailsViewModel(PurchaseReturnDetails purchaseReturn)
{
    public PurchaseReturnDetails Return { get; } = purchaseReturn;

    public List<string> Errors { get; } = [];

    public string? RejectReason { get; set; }

    public string? DispatchReference { get; set; }
}

public static class PurchaseReturnLabels
{
    public static (string Text, string Badge) Status(PurchaseReturnStatus status) => status switch
    {
        PurchaseReturnStatus.PendingApproval => ("Waiting for approval", "gp-badge--warning"),
        PurchaseReturnStatus.Approved => ("Approved, to send", "gp-badge--info"),
        PurchaseReturnStatus.Dispatched => ("Sent back", "gp-badge--success"),
        PurchaseReturnStatus.Rejected => ("Rejected", "gp-badge--danger"),
        _ => (status.ToString(), "gp-badge--neutral"),
    };
}
