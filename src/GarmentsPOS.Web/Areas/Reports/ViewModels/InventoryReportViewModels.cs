using GarmentsPOS.Application.Features.Reports;

namespace GarmentsPOS.Web.Areas.Reports.ViewModels;

public sealed record InventoryReportViewModel(InventoryReportQuery Query, InventoryReport? Report, IReadOnlyList<string> Errors);
