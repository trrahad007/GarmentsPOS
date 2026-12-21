using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Domain.Inventory;

namespace GarmentsPOS.Application.Features.Reports;

public sealed record InventoryReportQuery(DateRangePreset Preset = DateRangePreset.Last30Days, DateOnly? From = null, DateOnly? To = null);

/// <summary>Stock held now in one warehouse or category: units, value at average cost and at selling price.</summary>
public sealed record StockValueGroup(string Name, int Units, int Items, decimal CostValue, decimal RetailValue)
{
    /// <summary>Margin the stock would make if sold at today's prices, in percent of the selling value (1 dp).</summary>
    public decimal? MarginPercent => RetailValue == 0m ? null : decimal.Round((RetailValue - CostValue) / RetailValue * 100m, 1, MidpointRounding.AwayFromZero);
}

/// <summary>Movements of one type in the range. Value is quantity × recorded unit cost.</summary>
public sealed record MovementTotal(StockTransactionType Type, int Movements, int UnitsIn, int UnitsOut, decimal Value);

/// <summary>An item in stock with no sale in the range.</summary>
public sealed record SlowMover(string Sku, string Product, int OnHand, decimal CostValue, DateOnly? LastSold);

public sealed record InventoryReport(
    DateRange Range,
    IReadOnlyList<StockValueGroup> ByWarehouse,
    IReadOnlyList<StockValueGroup> ByCategory,
    IReadOnlyList<MovementTotal> Movements,
    IReadOnlyList<SlowMover> SlowMovers,
    int SlowMoverItems,
    decimal SlowMoverValue,
    int RejectionsWaiting,
    int RejectedUnitsWaiting)
{
    public const int SlowMoversShown = 15;

    public int Units => ByWarehouse.Sum(w => w.Units);

    public decimal CostValue => ByWarehouse.Sum(w => w.CostValue);

    public decimal RetailValue => ByWarehouse.Sum(w => w.RetailValue);

    public decimal? MarginPercent => RetailValue == 0m ? null : decimal.Round((RetailValue - CostValue) / RetailValue * 100m, 1, MidpointRounding.AwayFromZero);
}
