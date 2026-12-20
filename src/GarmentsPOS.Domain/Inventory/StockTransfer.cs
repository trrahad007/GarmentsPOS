using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.Common;

namespace GarmentsPOS.Domain.Inventory;

public enum StockTransferStatus
{
    Completed,
}

/// <summary>
/// Goods moved from one warehouse to another (INV-06). Posted on save: every line leaves the source
/// (<c>TransferOut</c>) and arrives at the destination (<c>TransferIn</c>) in one transaction. Never edited or deleted;
/// a mistake is undone by a transfer back.
/// </summary>
public sealed class StockTransfer : AuditableEntity, IFinancialRecord
{
    public const int NotesLength = 500;

    public required string TransferNumber { get; set; }

    public int FromWarehouseId { get; set; }

    public Warehouse? FromWarehouse { get; set; }

    public int ToWarehouseId { get; set; }

    public Warehouse? ToWarehouse { get; set; }

    public StockTransferStatus Status { get; set; } = StockTransferStatus.Completed;

    public string? Notes { get; set; }

    public DateTime CompletedAt { get; set; }

    public string? CompletedById { get; set; }

    /// <summary>The transfer this one moves back, when it undoes a mistake.</summary>
    public int? ReversesTransferId { get; set; }

    public List<StockTransferLine> Lines { get; } = [];
}

public sealed class StockTransferLine : Entity
{
    public int StockTransferId { get; set; }

    public StockTransfer? StockTransfer { get; set; }

    public int VariantId { get; set; }

    public ProductVariant? Variant { get; set; }

    public int Quantity { get; set; }

    /// <summary>The variant's average cost when moved (the value moved; average cost itself doesn't change).</summary>
    public decimal UnitCost { get; set; }
}
