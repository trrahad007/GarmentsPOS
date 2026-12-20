using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Purchasing;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GarmentsPOS.Web.Areas.Purchasing.ViewModels;

public sealed record GoodsReceiptListViewModel(PagedResult<GoodsReceiptRow> Rows, GoodsReceiptQuery Query)
{
    public bool IsFiltered => !string.IsNullOrEmpty(Query.Search) || Query.SupplierId is not null || Query.From is not null || Query.To is not null;
}

/// <summary>One row of the receiving form. Empty boxes bind as null and count as 0.</summary>
public sealed class ReceiveLineInput
{
    public int PurchaseOrderLineId { get; set; }

    public int? Accepted { get; set; }

    public int? Rejected { get; set; }

    public int? RejectionReasonId { get; set; }

    public string? Notes { get; set; }
}

public sealed class ReceiveGoodsViewModel
{
    /// <summary>The order as loaded from the server; never bound from the form.</summary>
    [BindNever]
    public ReceivingForm? Form { get; set; }

    public Guid Version { get; set; }

    public string? SupplierInvoiceNumber { get; set; }

    public string? Notes { get; set; }

    public List<ReceiveLineInput> Lines { get; set; } = [];

    /// <summary>The entered value for an order line, if the form is being shown again after an error.</summary>
    public ReceiveLineInput? Entered(int purchaseOrderLineId) => Lines.FirstOrDefault(l => l.PurchaseOrderLineId == purchaseOrderLineId);

    public GoodsReceiptInput ToInput() => new()
    {
        Version = Version,
        SupplierInvoiceNumber = SupplierInvoiceNumber,
        Notes = Notes,
        Lines = Lines.Select(l => new GoodsReceiptLineInput(l.PurchaseOrderLineId, l.Accepted ?? 0, l.Rejected ?? 0, l.RejectionReasonId, l.Notes)).ToList(),
    };
}

public sealed record GoodsReceiptPrintViewModel(GoodsReceiptDetails Receipt, bool AutoPrint);
