using GarmentsPOS.Application.Features.Reports;

namespace GarmentsPOS.Web.Areas.Reports.ViewModels;

public sealed record PurchasingReportViewModel(PurchasingReportQuery Query, PurchasingReport? Report, IReadOnlyList<string> Errors);
