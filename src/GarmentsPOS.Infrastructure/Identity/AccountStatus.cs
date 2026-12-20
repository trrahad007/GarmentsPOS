using GarmentsPOS.Domain.People;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Infrastructure.Identity;

/// <summary>
/// Whether a login may be used: the user must be active; a supplier-portal login also needs its supplier to be
/// active and not removed (deactivating a supplier locks out all of its portal users at once); a staff login linked
/// to an employee needs that employee to be current (active or on leave, not resigned, terminated or removed).
/// </summary>
public static class AccountStatus
{
    public static async Task<bool> IsActiveAsync(AppDbContext db, ApplicationUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(user);
        if (!user.IsActive)
        {
            return false;
        }

        if (user.EmployeeId is { } employeeId)
        {
            // The soft-delete filter hides removed employees, so a removed employee counts as gone.
            return await db.Employees.AsNoTracking().AnyAsync(
                e => e.Id == employeeId && (e.EmploymentStatus == EmploymentStatus.Active || e.EmploymentStatus == EmploymentStatus.OnLeave),
                cancellationToken).ConfigureAwait(false);
        }

        if (user.SupplierId is not { } supplierId)
        {
            return true;
        }

        // The soft-delete filter hides removed suppliers, so a removed supplier counts as inactive.
        return await db.Suppliers.AsNoTracking().AnyAsync(s => s.Id == supplierId && s.IsActive, cancellationToken).ConfigureAwait(false);
    }
}
