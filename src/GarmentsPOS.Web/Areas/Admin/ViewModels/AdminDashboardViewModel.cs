using GarmentsPOS.Application.Features.Administration;
using GarmentsPOS.Application.Features.Dashboards;
using GarmentsPOS.Application.Features.Reports;

namespace GarmentsPOS.Web.Areas.Admin.ViewModels;

/// <summary>The admin dashboard (DSH-03): accounts and sign-ins, today's sales, and the latest record changes.</summary>
public sealed record AdminDashboardViewModel(AdminDashboard Accounts, SalesSummary? Today, IReadOnlyList<AuditLogRow> RecentChanges);
