using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Common;

namespace GarmentsPOS.Domain.Inventory;

/// <summary>Why stock is being corrected.</summary>
public enum StockAdjustmentReason
{
    Damage,
    LossOrTheft,
    CountCorrection,
    Found,
    Other,
}

public enum StockAdjustmentStatus
{
    PendingApproval,
    Approved,
    Rejected,
}

/// <summary>
/// A correction to stock in one warehouse (INV-05): requested with a reason, approved by someone else, then posted as
/// <c>AdjustmentIn</c>/<c>AdjustmentOut</c> movements. Damaged goods taken out of stock can be held in the rejections register.
/// Never edited after the decision and never deleted.
/// </summary>
public sealed class StockAdjustment : AuditableEntity, IFinancialRecord, IConcurrencyVersioned
{
    public const int NotesLength = 500;

    public required string AdjustmentNumber { get; set; }

    public int WarehouseId { get; set; }

    public Warehouse? Warehouse { get; set; }

    public StockAdjustmentReason Reason { get; set; }

    /// <summary>What happened, in the requester's words (required).</summary>
    public required string Notes { get; set; }

    /// <summary>Set when damaged goods going out are held in the rejections register instead of written off.</summary>
    public int? RejectionReasonId { get; set; }

    public RejectionReason? RejectionReason { get; set; }

    public StockAdjustmentStatus Status { get; set; }

    public DateTime RequestedAt { get; set; }

    public string? RequestedById { get; set; }

    public DateTime? ApprovedAt { get; set; }

    public string? ApprovedById { get; set; }

    public DateTime? RejectedAt { get; set; }

    public string? RejectedById { get; set; }

    public string? RejectionNote { get; set; }

    public Guid Version { get; set; }

    public List<StockAdjustmentLine> Lines { get; } = [];
}

public sealed class StockAdjustmentLine : Entity
{
    public int StockAdjustmentId { get; set; }

    public StockAdjustment? StockAdjustment { get; set; }

    public int VariantId { get; set; }

    public ProductVariant? Variant { get; set; }

    /// <summary>Signed: positive adds stock, negative takes it out. Never zero.</summary>
    public int QuantityChange { get; set; }

    /// <summary>The variant's average cost when the adjustment was posted (null until approved).</summary>
    public decimal? UnitCost { get; set; }
}
