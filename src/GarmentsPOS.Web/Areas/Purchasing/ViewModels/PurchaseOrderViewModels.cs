using System.ComponentModel.DataAnnotations;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Purchasing;
using GarmentsPOS.Domain.Purchasing;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GarmentsPOS.Web.Areas.Purchasing.ViewModels;

public sealed record PurchaseOrderListViewModel(PagedResult<PurchaseOrderRow> Rows, PurchaseOrderQuery Query, bool CanCreate)
{
    public bool IsFiltered => !string.IsNullOrEmpty(Query.Search) || Query.Status is not null || Query.SupplierId is not null || Query.From is not null || Query.To is not null;
}

public sealed record PurchaseOrderDetailsViewModel(
    PurchaseOrderDetails Order,
    bool CanEdit,
    bool CanApprove = false,
    bool CanCancel = false,
    bool SelfApprovalBlocked = false,
    string? CurrentUserId = null,
    bool CanReceive = false,
    IReadOnlyList<GoodsReceiptRow>? Receipts = null)
{
    public bool ShowReceive => CanReceive && PurchaseOrderStatuses.IsReceivable(Order.Status) && Order.UnitsReceived < Order.Units;

    public bool IsEditable => CanEdit && PurchaseOrderStatuses.IsEditable(Order.Status);

    public bool CanSubmit => CanEdit && Order.Status == PurchaseOrderStatus.Draft && Order.Lines.Count > 0;

    public bool ShowDecision => CanApprove && Order.Status == PurchaseOrderStatus.PendingApproval;

    /// <summary>The self-approval setting is on and this user raised the order: they may reject but not approve.</summary>
    public bool IsOwnOrder => SelfApprovalBlocked && CurrentUserId is not null && Order.RaisedByUserIds.Contains(CurrentUserId);

    public bool ShowCancel => CanCancel && PurchaseOrderStatuses.IsCancellable(Order.Status) && Order.UnitsReceived == 0;

    public bool ShowShortClose => CanCancel && Order.Status == PurchaseOrderStatus.PartiallyReceived;
}

public sealed class PurchaseOrderFormViewModel
{
    [BindNever]
    public int? Id { get; set; }

    [BindNever]
    public string? PoNumber { get; set; }

    [Required(ErrorMessage = "Choose a supplier.")]
    [Display(Name = "Supplier")]
    public int? SupplierId { get; set; }

    [Required(ErrorMessage = "Choose the warehouse to deliver to.")]
    [Display(Name = "Deliver to")]
    public int? WarehouseId { get; set; }

    [Display(Name = "Expected delivery")]
    public DateOnly? ExpectedDeliveryDate { get; set; }

    [StringLength(PurchaseOrder.NotesLength, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Notes { get; set; }

    public Guid Version { get; set; }

    public List<PurchaseOrderLineFormInput> Lines { get; set; } = [];

    [BindNever]
    public PurchaseOrderFormOptions Options { get; set; } = new([], [], []);

    /// <summary>Descriptions of the variants on the form (SKU, product, colour, size), for redisplay.</summary>
    [BindNever]
    public IReadOnlyDictionary<int, OrderableVariant> Variants { get; set; } = new Dictionary<int, OrderableVariant>();

    public bool IsNew => Id is null;

    public PurchaseOrderInput ToInput() => new()
    {
        SupplierId = SupplierId,
        WarehouseId = WarehouseId,
        ExpectedDeliveryDate = ExpectedDeliveryDate,
        Notes = Notes,
        Version = Version,
        Lines = Lines.Select(l => new PurchaseOrderLineInput(l.VariantId, l.Quantity ?? 0, l.UnitCost ?? 0)).ToList(),
    };

    public static PurchaseOrderFormViewModel From(int id, string poNumber, PurchaseOrderInput input) => new()
    {
        Id = id,
        PoNumber = poNumber,
        SupplierId = input.SupplierId,
        WarehouseId = input.WarehouseId,
        ExpectedDeliveryDate = input.ExpectedDeliveryDate,
        Notes = input.Notes,
        Version = input.Version,
        Lines = input.Lines.Select(l => new PurchaseOrderLineFormInput { VariantId = l.VariantId, Quantity = l.Quantity, UnitCost = l.UnitCost }).ToList(),
    };
}

public sealed class PurchaseOrderLineFormInput
{
    public int VariantId { get; set; }

    [Range(0, PurchaseOrderLimits.MaxQuantity, ErrorMessage = "Quantities must be from 0 to {2}.")]
    public int? Quantity { get; set; }

    [Range(typeof(decimal), "0", "9999999.9999", ErrorMessage = "Unit costs must be between 0 and 9,999,999.9999.")]
    public decimal? UnitCost { get; set; }
}

public static class PurchaseOrderLabels
{
    public static (string Text, string Badge) Status(PurchaseOrderStatus status) => status switch
    {
        PurchaseOrderStatus.Draft => ("Draft", "gp-badge--neutral"),
        PurchaseOrderStatus.PendingApproval => ("Awaiting approval", "gp-badge--warning"),
        PurchaseOrderStatus.Approved => ("Approved", "gp-badge--info"),
        PurchaseOrderStatus.Rejected => ("Rejected", "gp-badge--danger"),
        PurchaseOrderStatus.SupplierConfirmed => ("Confirmed by supplier", "gp-badge--info"),
        PurchaseOrderStatus.SupplierRejected => ("Declined by supplier", "gp-badge--danger"),
        PurchaseOrderStatus.PartiallyReceived => ("Partly received", "gp-badge--warning"),
        PurchaseOrderStatus.Received => ("Received", "gp-badge--success"),
        PurchaseOrderStatus.Closed => ("Closed", "gp-badge--neutral"),
        PurchaseOrderStatus.Cancelled => ("Cancelled", "gp-badge--neutral"),
        _ => (status.ToString(), "gp-badge--neutral"),
    };

    public static string Cost(decimal cost) =>
        "৳" + (decimal.Round(cost, 2) == cost ? cost.ToString("#,##0.00", System.Globalization.CultureInfo.InvariantCulture) : cost.ToString("#,##0.00##", System.Globalization.CultureInfo.InvariantCulture));
}

public sealed record PurchaseOrderPrintViewModel(PurchaseOrderDetails Order, bool AutoPrint)
{
    /// <summary>Why the printout is not a valid order to deliver against, or null when it is.</summary>
    public string? NotValidBecause => Order.Status switch
    {
        PurchaseOrderStatus.Draft => "Draft: not an order yet",
        PurchaseOrderStatus.PendingApproval => "Awaiting approval: not an order yet",
        PurchaseOrderStatus.Rejected => "Not approved: not a valid order",
        PurchaseOrderStatus.Cancelled => "Cancelled: do not deliver",
        PurchaseOrderStatus.SupplierRejected => "Declined by the supplier",
        _ => null,
    };
}
