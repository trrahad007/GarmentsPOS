namespace GarmentsPOS.Application.Features.Dashboards;

/// <summary>Figures for the Admin dashboard. Only data that exists today is reported; nothing is estimated.</summary>
public sealed record AdminDashboard(
    int ActiveEmployees,
    int ActiveUsers,
    int InactiveUsers,
    int LockedOutUsers,
    int ActiveSuppliers,
    IReadOnlyList<UserActivityRow> RecentActivity);

public sealed record UserActivityRow(DateTime AtUtc, string? UserName, string Activity, string? IpAddress, bool IsWarning);

public sealed record ManagerDashboard(int ActiveEmployees, int ActiveSuppliers);

public sealed record SupplierProfile(string SupplierCode, string SupplierName, string? CompanyName, string? ContactPerson, string? Phone, string? Email, string? Address, int PaymentTermsDays);

/// <summary>Dashboard queries that need Identity data (implemented in Infrastructure).</summary>
public interface IAdminDashboardQueries
{
    Task<AdminDashboard> GetAsync(CancellationToken cancellationToken = default);
}
