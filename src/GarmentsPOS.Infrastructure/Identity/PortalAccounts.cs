using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Infrastructure.Identity;

public sealed class PortalAccounts(AppDbContext db) : IPortalAccounts
{
    public async Task<IReadOnlyDictionary<int, int>> CountBySupplierAsync(IReadOnlyCollection<int> supplierIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(supplierIds);
        var ids = supplierIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<int, int>();
        }

        return await db.Users.AsNoTracking().Where(u => u.SupplierId != null && ids.Contains(u.SupplierId.Value))
            .GroupBy(u => u.SupplierId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PortalAccount>> ForSupplierAsync(int supplierId, CancellationToken cancellationToken = default) =>
        await db.Users.AsNoTracking().Where(u => u.SupplierId == supplierId)
            .OrderBy(u => u.FullName)
            .Select(u => new PortalAccount(u.UserName!, u.FullName, u.Email, u.IsActive, u.LastLoginAt))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
}
