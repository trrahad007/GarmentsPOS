using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Infrastructure.Identity;

public sealed class UserDirectory(AppDbContext db) : IUserDirectory
{
    public async Task<IReadOnlyList<string>> ActiveUserIdsInRoleAsync(string role, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        var normalized = role.ToUpperInvariant();
        return await (
                from user in db.Users
                join link in db.UserRoles on user.Id equals link.UserId
                join r in db.Roles on link.RoleId equals r.Id
                where r.NormalizedName == normalized && user.IsActive
                select user.Id)
            .Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> ActiveUserIdsForSupplierAsync(int supplierId, CancellationToken cancellationToken = default) =>
        await db.Users.Where(u => u.SupplierId == supplierId && u.IsActive).Select(u => u.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
}
