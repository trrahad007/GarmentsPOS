using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Domain.Inventory;

namespace GarmentsPOS.Web.Areas.Inventory.ViewModels;

public sealed record StockIndexViewModel(
    PagedResult<StockProductRow> Rows,
    StockProductQuery Query,
    IReadOnlyList<CategoryOption> Categories,
    IReadOnlyList<WarehouseOption> Warehouses,
    bool ShowValue)
{
    public bool IsFiltered => !string.IsNullOrEmpty(Query.Search) || Query.CategoryId is not null || Query.WarehouseId is not null || Query.LowOnly;
}

public sealed record ProductStockViewModel(ProductStock Stock, int? WarehouseId, bool ShowValue)
{
    public string Scope => WarehouseId is { } id ? Stock.Warehouses.FirstOrDefault(w => w.Id == id)?.Name ?? "Warehouse" : "All warehouses";
}

public sealed record MovementsViewModel(
    PagedResult<MovementRow> Rows,
    MovementQuery Query,
    IReadOnlyList<WarehouseOption> Warehouses,
    bool ShowCost)
{
    public bool IsFiltered => !string.IsNullOrEmpty(Query.Search) || Query.WarehouseId is not null || Query.Type is not null
        || Query.From is not null || Query.To is not null || Query.VariantId is not null;
}

public sealed record LowStockViewModel(PagedResult<LowStockRow> Rows, LowStockQuery Query, IReadOnlyList<WarehouseOption> Warehouses)
{
    public bool IsFiltered => !string.IsNullOrEmpty(Query.Search) || Query.WarehouseId is not null;
}

public static class StockLabels
{
    public static string TypeName(StockTransactionType type) => type switch
    {
        StockTransactionType.OpeningBalance => "Opening stock",
        StockTransactionType.GoodsReceipt => "Goods received",
        StockTransactionType.Sale => "Sale",
        StockTransactionType.SaleCancellation => "Sale cancelled",
        StockTransactionType.SalesReturn => "Customer return",
        StockTransactionType.PurchaseReturn => "Returned to supplier",
        StockTransactionType.AdjustmentIn => "Adjustment in",
        StockTransactionType.AdjustmentOut => "Adjustment out",
        StockTransactionType.TransferIn => "Transfer in",
        StockTransactionType.TransferOut => "Transfer out",
        StockTransactionType.RejectionRestock => "Restocked from rejects",
        _ => type.ToString(),
    };

    public static (string Text, string Badge) Level(StockLevel level) => level switch
    {
        StockLevel.Out => ("Out of stock", "gp-badge--danger"),
        StockLevel.Low => ("Low", "gp-badge--warning"),
        _ => ("In stock", "gp-badge--success"),
    };

    public static string Signed(int change) => change > 0 ? $"+{change:N0}" : change.ToString("N0", System.Globalization.CultureInfo.CurrentCulture).Replace("-", "−", StringComparison.Ordinal);
}

public sealed record InventoryDashboardViewModel(GarmentsPOS.Application.Features.Inventory.StockSummary Stock, GarmentsPOS.Application.Features.Dashboards.InventoryOverview? Overview);
