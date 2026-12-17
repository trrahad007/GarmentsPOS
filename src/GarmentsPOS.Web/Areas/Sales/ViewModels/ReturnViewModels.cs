using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Common.Settings;
using GarmentsPOS.Application.Features.Sales;
using GarmentsPOS.Domain.Sales;

namespace GarmentsPOS.Web.Areas.Sales.ViewModels;

public sealed record ReturnListViewModel(PagedResult<SalesReturnRow> Rows, SalesReturnQuery Query, bool CanCreate, string? Search, string? SearchError)
{
    public bool IsFiltered => Query.Status is not null;
}

/// <summary>One line of the return form: which sale line, how many, and in what condition. Prices never come from the form.</summary>
public sealed class ReturnLineInput
{
    public int SaleLineId { get; set; }

    public int Quantity { get; set; }

    public ReturnCondition Condition { get; set; }

    public int? RejectionReasonId { get; set; }
}

public sealed class ReturnInput
{
    public List<ReturnLineInput> Lines { get; set; } = [];

    public string? Reason { get; set; }

    public int? RefundPaymentMethodId { get; set; }

    public string? RefundReference { get; set; }

    public SalesReturnRequest ToRequest(int saleId) => new(saleId,
        Lines.Select(l => new ReturnLineRequest(l.SaleLineId, l.Quantity, l.Condition, l.RejectionReasonId)).ToList(),
        Reason, RefundPaymentMethodId, RefundReference);
}

public sealed record ReturnFormViewModel(
    ReturnableSale Sale,
    IReadOnlyList<PosPaymentMethod> Methods,
    IReadOnlyList<(int Id, string Name)> DamageReasons,
    ReturnInput Input,
    IReadOnlyList<string> Errors)
{
    public int QuantityFor(int saleLineId) => Input.Lines.FirstOrDefault(l => l.SaleLineId == saleLineId)?.Quantity ?? 0;

    public ReturnLineInput? InputFor(int saleLineId) => Input.Lines.FirstOrDefault(l => l.SaleLineId == saleLineId);
}

public sealed record ReturnDetailsViewModel(SalesReturnDetails Return, IReadOnlyList<string> Errors, string? RejectReason = null);

public sealed record ReturnSlipViewModel(SalesReturnDetails Return, ShopProfile Shop, bool AutoPrint);

public static class ReturnLabels
{
    public static (string Text, string Badge) Status(SalesReturnStatus status) => status switch
    {
        SalesReturnStatus.Completed => ("Completed", "gp-badge--success"),
        SalesReturnStatus.PendingApproval => ("Waiting for approval", "gp-badge--warning"),
        _ => ("Rejected", "gp-badge--danger"),
    };

    public static string Condition(ReturnCondition condition) => condition == ReturnCondition.Resellable ? "Back in stock" : "Held apart";
}
