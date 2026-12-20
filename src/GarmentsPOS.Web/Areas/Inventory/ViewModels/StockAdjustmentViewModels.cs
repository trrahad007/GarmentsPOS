using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Domain.Inventory;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GarmentsPOS.Web.Areas.Inventory.ViewModels;

public sealed record StockAdjustmentListViewModel(PagedResult<StockAdjustmentRow> Rows, StockAdjustmentQuery Query, bool CanRequest)
{
    public bool IsFiltered => Query.Status is not null;
}

public sealed class StockAdjustmentLineInput
{
    public string? Code { get; set; }

    public int QuantityChange { get; set; }
}

public sealed class StockAdjustmentFormViewModel
{
    /// <summary>Empty rows shown on a new form.</summary>
    public const int BlankRows = 6;

    [BindNever]
    public StockAdjustmentForm? Form { get; set; }

    public int WarehouseId { get; set; }

    public StockAdjustmentReason Reason { get; set; } = StockAdjustmentReason.CountCorrection;

    public string? Notes { get; set; }

    public int? RejectionReasonId { get; set; }

    public List<StockAdjustmentLineInput> Lines { get; set; } = [];

    [BindNever]
    public List<string> Errors { get; } = [];

    /// <summary>The posted rows plus enough blank ones to keep adding.</summary>
    public IReadOnlyList<StockAdjustmentLineInput> RowsToShow()
    {
        var rows = Lines.Where(l => !string.IsNullOrWhiteSpace(l.Code) || l.QuantityChange != 0).ToList();
        var target = Math.Min(Math.Max(BlankRows, rows.Count + 2), StockAdjustmentService.MaxLines); // computed once
        while (rows.Count < target)
        {
            rows.Add(new StockAdjustmentLineInput());
        }

        return rows;
    }

    public StockAdjustmentRequest ToRequest() =>
        new(WarehouseId, Reason, Notes, Lines.Select(l => new StockAdjustmentLineRequest(l.Code, l.QuantityChange)).ToList(), RejectionReasonId);
}

public sealed class StockAdjustmentDetailsViewModel(StockAdjustmentDetails adjustment)
{
    public StockAdjustmentDetails Adjustment { get; } = adjustment;

    public List<string> Errors { get; } = [];

    public string? RejectionNote { get; set; }
}

public static class StockAdjustmentLabels
{
    public static IReadOnlyList<(StockAdjustmentReason Value, string Text)> Reasons { get; } =
    [
        (StockAdjustmentReason.CountCorrection, "Count correction"),
        (StockAdjustmentReason.Damage, "Damaged"),
        (StockAdjustmentReason.LossOrTheft, "Lost or stolen"),
        (StockAdjustmentReason.Found, "Found"),
        (StockAdjustmentReason.Other, "Other"),
    ];

    public static string Reason(StockAdjustmentReason reason) => Reasons.FirstOrDefault(r => r.Value == reason).Text ?? reason.ToString();

    public static (string Text, string Badge) Status(StockAdjustmentStatus status) => status switch
    {
        StockAdjustmentStatus.PendingApproval => ("Waiting for approval", "gp-badge--warning"),
        StockAdjustmentStatus.Approved => ("Posted", "gp-badge--success"),
        _ => ("Rejected", "gp-badge--danger"),
    };

    public static string Change(int quantity) => quantity > 0 ? $"+{quantity}" : quantity.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
