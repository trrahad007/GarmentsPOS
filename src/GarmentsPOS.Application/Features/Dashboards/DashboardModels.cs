namespace GarmentsPOS.Application.Features.Dashboards;

/// <summary>Figures for the Admin dashboard. Only data that exists today is reported; nothing is estimated.</summary>
public sealed record AdminDashboard(
    int ActiveEmployees,
    int ActiveUsers,
    int InactiveUsers,
    int LockedOutUsers,
    int ActiveSuppliers,
    IReadOnlyList<UserActivityRow> RecentActivity,
    int FailedSignInsLast24Hours = 0,
    int MustChangePassword = 0);

public sealed record UserActivityRow(DateTime AtUtc, string? UserName, string Activity, string? IpAddress, bool IsWarning);

public sealed record ManagerDashboard(int ActiveEmployees, int ActiveSuppliers);

/// <summary>A purchase order still to be received in full.</summary>
public sealed record DeliveryRow(int Id, string PoNumber, string SupplierName, DateOnly? ExpectedDeliveryDate, int UnitsOutstanding, bool IsLate);

/// <summary>The inventory officer's work list (DSH-05): deliveries to receive, rejections and adjustments waiting.</summary>
public sealed record InventoryOverview(
    int DeliveriesToReceive,
    IReadOnlyList<DeliveryRow> NextDeliveries,
    int RejectionsWaiting,
    int RejectedUnitsWaiting,
    int AdjustmentsWaiting,
    int MyAdjustmentsWaiting,
    int TransfersToday);

public sealed record SupplierProfile(string SupplierCode, string SupplierName, string? CompanyName, string? ContactPerson, string? Phone, string? Email, string? Address, int PaymentTermsDays);

/// <summary>Dashboard queries that need Identity data (implemented in Infrastructure).</summary>
public interface IAdminDashboardQueries
{
    Task<AdminDashboard> GetAsync(CancellationToken cancellationToken = default);
}
