namespace GarmentsPOS.Application.Features.Administration;

public sealed record PaymentMethodRow(int Id, string Name, string Code, bool IsCash, bool RequiresReference, bool IsActive, int SortOrder, int Payments);

public sealed record PaymentMethodInput
{
    /// <summary>Only for a new method; fixed once created (payments and reports refer to it).</summary>
    public string? Code { get; init; }

    public string Name { get; init; } = string.Empty;

    public bool RequiresReference { get; init; }

    public bool IsActive { get; init; } = true;

    public int SortOrder { get; init; }
}

public sealed record RegisterRow(int Id, string Name, int WarehouseId, string Warehouse, bool IsActive, bool HasOpenSession);

public sealed record RegisterInput
{
    public string Name { get; init; } = string.Empty;

    public int? WarehouseId { get; init; }

    public bool IsActive { get; init; } = true;
}

public sealed record WarehouseOption(int Id, string Name);
