using GarmentsPOS.Application.Features.Reports;

namespace GarmentsPOS.Web.Areas.Reports.ViewModels;

public sealed record ProfitAndLossViewModel(ProfitAndLossQuery Query, ProfitAndLossReport? Report, IReadOnlyList<string> Errors);
