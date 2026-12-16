namespace GarmentsPOS.Application.Features.Inventory;

/// <summary>Moving weighted average cost, across all warehouses (docs/BUSINESS_WORKFLOWS.md §1 step 7).</summary>
public static class AverageCost
{
    /// <summary>(onHand × oldAverage + quantity × unitCost) / (onHand + quantity), to 4 decimals. Negative stock counts as none.</summary>
    public static decimal Blend(int onHandAllWarehouses, decimal oldAverage, int quantity, decimal unitCost)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        var onHand = Math.Max(onHandAllWarehouses, 0);
        return decimal.Round((onHand * oldAverage + quantity * unitCost) / (onHand + quantity), 4, MidpointRounding.AwayFromZero);
    }
}
