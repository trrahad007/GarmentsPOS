using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Infrastructure.Identity;

/// <summary>
/// Whether a login may be used: the user must be active, and a supplier-portal login also needs its supplier to be
/// active and not removed. Deactivating a supplier therefore locks out all of its portal users at once.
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

        if (user.SupplierId is not { } supplierId)
        {
            return true;
        }

        // The soft-delete filter hides removed suppliers, so a removed supplier counts as inactive.
        return await db.Suppliers.AsNoTracking().AnyAsync(s => s.Id == supplierId && s.IsActive, cancellationToken).ConfigureAwait(false);
    }
}
