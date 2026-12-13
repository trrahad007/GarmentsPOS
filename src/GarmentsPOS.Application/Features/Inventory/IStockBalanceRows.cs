namespace GarmentsPOS.Application.Features.Inventory;

/// <summary>
/// Creates the empty balance row for a variant/warehouse without touching the change tracker, tolerating a
/// concurrent creator. Implemented in Infrastructure with a parameterised INSERT … WHERE NOT EXISTS.
/// Used only by <see cref="StockService"/>.
/// </summary>
public interface IStockBalanceRows
{
    Task EnsureAsync(int variantId, int warehouseId, CancellationToken cancellationToken = default);
}
