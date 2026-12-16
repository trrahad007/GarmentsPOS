using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Common;

namespace GarmentsPOS.Domain.Inventory;

/// <summary>Why goods were rejected (Damaged, Stained, Wrong size …), for consistent reports.</summary>
public sealed class RejectionReason : Entity
{
    public const int NameLength = 60;

    public required string Name { get; set; }

    public bool IsActive { get; set; } = true;

    public int SortOrder { get; set; }
}

public enum RejectionSource
{
    GoodsReceipt,
    SalesReturn,
    StockAdjustment,
}

/// <summary>What happens to rejected goods. Resolving them (return, scrap, restock) is INV-04.</summary>
public enum RejectionDisposition
{
    Pending,
    ReturnToSupplier,
    Scrapped,
    RepairedAndRestocked,
}

/// <summary>
/// Rejected goods (docs/DATABASE_DESIGN.md §3.3). They are never part of <see cref="StockBalance"/>: they sit here,
/// in the warehouse where they were rejected, until resolved.
/// </summary>
public sealed class Rejection : AuditableEntity
{
    public const int NotesLength = 500;

    public int VariantId { get; set; }

    public ProductVariant? Variant { get; set; }

    public int WarehouseId { get; set; }

    public Warehouse? Warehouse { get; set; }

    public RejectionSource SourceType { get; set; }

    public int SourceId { get; set; }

    public int? SourceLineId { get; set; }

    public int Quantity { get; set; }

    public int RejectionReasonId { get; set; }

    public RejectionReason? RejectionReason { get; set; }

    public string? Notes { get; set; }

    public RejectionDisposition Disposition { get; set; } = RejectionDisposition.Pending;

    public int QuantityResolved { get; set; }

    public DateTime RejectedAt { get; set; }
}
