using GarmentsPOS.Domain.Common;

namespace GarmentsPOS.Domain.Administration;

/// <summary>A system setting stored as a key/value pair. Typed access is provided by the Application layer.</summary>
public sealed class Setting : IAuditable
{
    public required string Key { get; set; }

    public required string Value { get; set; }

    public DateTime CreatedAt { get; set; }

    public string? CreatedById { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public string? UpdatedById { get; set; }
}
