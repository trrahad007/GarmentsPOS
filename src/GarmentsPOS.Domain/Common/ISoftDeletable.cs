namespace GarmentsPOS.Domain.Common;

/// <summary>
/// Master data that keeps its history: removing it marks the row as deleted instead of deleting it,
/// and deleted rows are hidden from normal queries.
/// </summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; set; }

    DateTime? DeletedAt { get; set; }

    string? DeletedById { get; set; }
}
