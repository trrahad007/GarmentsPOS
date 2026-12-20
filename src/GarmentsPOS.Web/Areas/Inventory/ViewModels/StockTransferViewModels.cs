using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Inventory;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GarmentsPOS.Web.Areas.Inventory.ViewModels;

public sealed record StockTransferListViewModel(PagedResult<StockTransferRow> Rows, StockTransferQuery Query, IReadOnlyList<AdjustmentOption> Warehouses)
{
    public bool IsFiltered => Query.WarehouseId is not null;
}

public sealed class StockTransferLineInput
{
    public string? Code { get; set; }

    public int Quantity { get; set; }
}

public sealed class StockTransferFormViewModel
{
    public const int BlankRows = 6;

    [BindNever]
    public StockTransferForm? Form { get; set; }

    public int FromWarehouseId { get; set; }

    public int ToWarehouseId { get; set; }

    public string? Notes { get; set; }

    public List<StockTransferLineInput> Lines { get; set; } = [];

    [BindNever]
    public List<string> Errors { get; } = [];

    public IReadOnlyList<StockTransferLineInput> RowsToShow()
    {
        var rows = Lines.Where(l => !string.IsNullOrWhiteSpace(l.Code) || l.Quantity != 0).ToList();
        var target = Math.Min(Math.Max(BlankRows, rows.Count + 2), StockTransferService.MaxLines);
        while (rows.Count < target)
        {
            rows.Add(new StockTransferLineInput());
        }

        return rows;
    }

    public StockTransferRequest ToRequest() =>
        new(FromWarehouseId, ToWarehouseId, Lines.Select(l => new StockTransferLineRequest(l.Code, l.Quantity)).ToList(), Notes);
}

public sealed class StockTransferDetailsViewModel(StockTransferDetails transfer)
{
    public StockTransferDetails Transfer { get; } = transfer;

    public List<string> Errors { get; } = [];
}
