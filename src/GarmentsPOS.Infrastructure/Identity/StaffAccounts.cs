using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Infrastructure.Identity;

public sealed class StaffAccounts(AppDbContext db) : IStaffAccounts
{
    public async Task<IReadOnlyDictionary<int, StaffAccount>> ForEmployeesAsync(IReadOnlyCollection<int> employeeIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(employeeIds);
        var ids = employeeIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<int, StaffAccount>();
        }

        var users = await db.Users.AsNoTracking().Where(u => u.EmployeeId != null && ids.Contains(u.EmployeeId.Value))
            .Select(u => new
            {
                EmployeeId = u.EmployeeId!.Value, u.UserName, u.IsActive, u.LastLoginAt,
                Role = db.UserRoles.Where(r => r.UserId == u.Id).Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => r.Name).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return users.GroupBy(u => u.EmployeeId)
            .ToDictionary(g => g.Key, g => g.Select(u => new StaffAccount(u.UserName!, u.Role, u.IsActive, u.LastLoginAt)).First());
    }
}
