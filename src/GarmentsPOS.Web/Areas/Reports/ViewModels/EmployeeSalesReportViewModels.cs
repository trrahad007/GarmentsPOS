using GarmentsPOS.Application.Features.Reports;

namespace GarmentsPOS.Web.Areas.Reports.ViewModels;

public sealed record EmployeeSalesReportViewModel(EmployeeSalesReportQuery Query, EmployeeSalesReport? Report, IReadOnlyList<string> Errors);
