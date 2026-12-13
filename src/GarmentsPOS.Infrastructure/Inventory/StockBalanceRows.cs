using System.Data.Common;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Infrastructure.Inventory;

public sealed class StockBalanceRows(AppDbContext db) : IStockBalanceRows
{
    public async Task EnsureAsync(int variantId, int warehouseId, CancellationToken cancellationToken = default)
    {
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO StockBalances (VariantId, WarehouseId, QuantityOnHand) SELECT {variantId}, {warehouseId}, 0 WHERE NOT EXISTS (SELECT 1 FROM StockBalances WHERE VariantId = {variantId} AND WarehouseId = {warehouseId})",
                cancellationToken).ConfigureAwait(false);
        }
        catch (DbException)
        {
            // A concurrent transaction may have created the row first (unique index); anything else is a real error.
            if (!await db.StockBalances.AnyAsync(b => b.VariantId == variantId && b.WarehouseId == warehouseId, cancellationToken).ConfigureAwait(false))
            {
                throw;
            }
        }
    }
}
