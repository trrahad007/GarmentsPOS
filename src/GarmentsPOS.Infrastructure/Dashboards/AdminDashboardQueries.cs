using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Features.Dashboards;
using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Infrastructure.Dashboards;

public sealed class AdminDashboardQueries(AppDbContext db, IClock clock) : IAdminDashboardQueries
{
    private static readonly HashSet<UserActivity> Warnings = [UserActivity.LoginFailed, UserActivity.LockedOut, UserActivity.LoginBlockedInactive];

    public async Task<AdminDashboard> GetAsync(CancellationToken cancellationToken = default)
    {
        var now = new DateTimeOffset(clock.UtcNow);
        var users = db.Users.AsNoTracking();
        var dayAgo = clock.UtcNow.AddHours(-24);

        var recent = await db.UserActivityLogs.AsNoTracking()
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
            .Take(10)
            .Select(a => new { a.CreatedAt, a.UserName, a.Activity, a.IpAddress })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return new AdminDashboard(
            ActiveEmployees: await db.Employees.CountAsync(e => e.EmploymentStatus == EmploymentStatus.Active, cancellationToken).ConfigureAwait(false),
            ActiveUsers: await users.CountAsync(u => u.IsActive, cancellationToken).ConfigureAwait(false),
            InactiveUsers: await users.CountAsync(u => !u.IsActive, cancellationToken).ConfigureAwait(false),
            LockedOutUsers: (await users.Where(u => u.LockoutEnd != null).Select(u => u.LockoutEnd).ToListAsync(cancellationToken).ConfigureAwait(false))
                .Count(end => end > now), // DateTimeOffset comparison is evaluated in memory for provider portability
            ActiveSuppliers: await db.Suppliers.CountAsync(s => s.IsActive, cancellationToken).ConfigureAwait(false),
            RecentActivity: recent.Select(a => new UserActivityRow(a.CreatedAt, a.UserName, Describe(a.Activity), a.IpAddress, Warnings.Contains(a.Activity))).ToList(),
            FailedSignInsLast24Hours: await db.UserActivityLogs.CountAsync(a => a.Activity == UserActivity.LoginFailed && a.CreatedAt >= dayAgo, cancellationToken).ConfigureAwait(false),
            MustChangePassword: await users.CountAsync(u => u.IsActive && u.MustChangePassword, cancellationToken).ConfigureAwait(false));
    }

    private static string Describe(UserActivity activity) => activity switch
    {
        UserActivity.LoginSucceeded => "Signed in",
        UserActivity.LoginFailed => "Failed sign-in",
        UserActivity.LoginBlockedInactive => "Sign-in blocked (deactivated)",
        UserActivity.LockedOut => "Locked out",
        UserActivity.Logout => "Signed out",
        UserActivity.PasswordChanged => "Changed password",
        UserActivity.PasswordReset => "Password reset by an administrator",
        _ => activity.ToString(),
    };
}
