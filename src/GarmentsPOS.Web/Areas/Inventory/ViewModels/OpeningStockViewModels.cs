using System.ComponentModel.DataAnnotations;
using GarmentsPOS.Application.Common.Paging;
using GarmentsPOS.Application.Features.Catalog;
using GarmentsPOS.Application.Features.Inventory;
using GarmentsPOS.Domain.Inventory;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace GarmentsPOS.Web.Areas.Inventory.ViewModels;

public sealed record OpeningStockIndexViewModel(PagedResult<ProductRow> Products, string? Search, bool IsOpen);

public sealed class OpeningStockFormViewModel
{
    [BindNever]
    public OpeningStockSheet? Sheet { get; set; }

    public int WarehouseId { get; set; }

    public List<OpeningStockLineInput> Lines { get; set; } = [];

    [StringLength(StockTransaction.NotesLength, ErrorMessage = "Use {1} characters or fewer.")]
    public string? Notes { get; set; }

    public OpeningStockInput ToInput() =>
        new(WarehouseId, Lines.Select(l => new OpeningStockLine(l.VariantId, l.Quantity ?? 0, l.UnitCost)).ToList(), Notes);

    /// <summary>The entered line for a variant, so a refused form shows what the user typed.</summary>
    public OpeningStockLineInput? LineFor(int variantId) => Lines.FirstOrDefault(l => l.VariantId == variantId);
}

public sealed class OpeningStockLineInput
{
    public int VariantId { get; set; }

    [Range(0, OpeningStockService.MaxQuantity, ErrorMessage = "Quantities must be from 0 to {2}.")]
    public int? Quantity { get; set; }

    [Range(typeof(decimal), "0", "9999999.9999", ErrorMessage = "Unit costs must be between 0 and 9,999,999.9999.")]
    public decimal? UnitCost { get; set; }
}
