using GarmentsPOS.Domain.Common;

namespace GarmentsPOS.Domain.Inventory;

/// <summary>A place that holds stock: the shop floor, a back store, another branch.</summary>
public sealed class Warehouse : AuditableEntity
{
    public const int CodeLength = 20;
    public const int NameLength = 100;
    public const int LocationLength = 200;

    public required string Code { get; set; }

    public required string Name { get; set; }

    public string? Location { get; set; }

    /// <summary>The POS may sell from this warehouse.</summary>
    public bool IsSellable { get; set; }

    /// <summary>Exactly one warehouse is the default for receiving and selling.</summary>
    public bool IsDefault { get; set; }

    public bool IsActive { get; set; } = true;
}
