using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Domain.Inventory;

namespace GarmentsPOS.Web.Areas.Inventory.ViewModels;

public sealed record RejectionListViewModel(PagedResult<RejectionRow> Rows, RejectionQuery Query)
{
    public bool IsFiltered => Query.Status != RejectionFilter.Pending || Query.Source is not null || !string.IsNullOrWhiteSpace(Query.Search);
}

/// <summary>Scrapping or restocking part of a rejection: how many, and what happened.</summary>
public sealed class ResolveRejectionInput
{
    public Guid Version { get; set; }

    public int Quantity { get; set; }

    public string? Notes { get; set; }
}

public sealed record RejectionDetailsViewModel(RejectionDetails Details, IReadOnlyList<string> Errors, ResolveRejectionInput? Input);

public static class RejectionLabels
{
    public static string Source(RejectionSource source) => source switch
    {
        RejectionSource.GoodsReceipt => "Refused at receiving",
        RejectionSource.SalesReturn => "Customer return",
        _ => "Stock adjustment",
    };

    public static (string Text, string Badge) Disposition(RejectionDisposition disposition, int outstanding) => outstanding > 0
        ? ("Waiting", "gp-badge--warning")
        : disposition switch
        {
            RejectionDisposition.Scrapped => ("Written off", "gp-badge--neutral"),
            RejectionDisposition.RepairedAndRestocked => ("Back in stock", "gp-badge--success"),
            RejectionDisposition.ReturnToSupplier => ("Returned to supplier", "gp-badge--success"),
            _ => ("Dealt with", "gp-badge--neutral"), // fully resolved, in more than one way
        };

    public static string Resolution(RejectionDisposition disposition) => disposition switch
    {
        RejectionDisposition.Scrapped => "Written off",
        RejectionDisposition.RepairedAndRestocked => "Repaired, back in stock",
        RejectionDisposition.ReturnToSupplier => "Returned to supplier",
        _ => "—",
    };
}
