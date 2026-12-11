using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Domain.People;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Dashboards;

/// <summary>Read-only dashboard figures for roles whose data lives in the business tables.</summary>
public sealed class DashboardService(IApplicationDbContext db, ICurrentUser currentUser)
{
    public async Task<ManagerDashboard> GetManagerDashboardAsync(CancellationToken cancellationToken = default) =>
        new(
            await db.Employees.CountAsync(e => e.EmploymentStatus == EmploymentStatus.Active, cancellationToken).ConfigureAwait(false),
            await db.Suppliers.CountAsync(s => s.IsActive, cancellationToken).ConfigureAwait(false));

    /// <summary>The signed-in supplier's own company profile. Never another supplier's (resource-level isolation).</summary>
    public async Task<SupplierProfile?> GetOwnSupplierProfileAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.SupplierId is not { } supplierId)
        {
            return null;
        }

        return await db.Suppliers.AsNoTracking()
            .Where(s => s.Id == supplierId)
            .Select(s => new SupplierProfile(s.SupplierCode, s.SupplierName, s.CompanyName, s.ContactPerson, s.Phone, s.Email, s.Address, s.PaymentTermsDays))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
