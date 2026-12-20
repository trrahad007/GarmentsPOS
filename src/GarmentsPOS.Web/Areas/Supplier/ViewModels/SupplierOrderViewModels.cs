using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Dashboards;
using GarmentsPOS.Application.Features.SupplierPortal;

namespace GarmentsPOS.Web.Areas.Supplier.ViewModels;

public sealed record SupplierOrdersViewModel(PagedResult<SupplierOrderRow> Rows, SupplierOrderQuery Query)
{
    public bool IsFiltered => !string.IsNullOrEmpty(Query.Search) || Query.Stage is not null || Query.From is not null || Query.To is not null;
}

public sealed record SupplierDashboardViewModel(SupplierProfile? Profile, SupplierPortalSummary Orders, SupplierBalance? Balance = null);

public static class SupplierStageLabels
{
    public static (string Text, string Badge) Of(SupplierOrderStage stage) => stage switch
    {
        SupplierOrderStage.AwaitingYourConfirmation => ("Awaiting your confirmation", "gp-badge--warning"),
        SupplierOrderStage.Confirmed => ("Confirmed", "gp-badge--info"),
        SupplierOrderStage.Declined => ("Declined", "gp-badge--danger"),
        SupplierOrderStage.PartlyDelivered => ("Partly delivered", "gp-badge--warning"),
        SupplierOrderStage.Delivered => ("Delivered", "gp-badge--success"),
        SupplierOrderStage.Closed => ("Closed", "gp-badge--neutral"),
        SupplierOrderStage.Cancelled => ("Cancelled", "gp-badge--neutral"),
        _ => (stage.ToString(), "gp-badge--neutral"),
    };
}

public sealed record SupplierOrderPrintViewModel(SupplierOrderDetails Order, bool AutoPrint);

public sealed record SupplierReceiptPrintViewModel(SupplierReceiptDetails Receipt, bool AutoPrint);
