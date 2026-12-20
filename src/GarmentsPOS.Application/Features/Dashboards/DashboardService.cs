using GarmentsPOS.Application.Common.Interfaces;
using GarmentsPOS.Application.Common.Time;
using GarmentsPOS.Application.Security;
using GarmentsPOS.Domain.Inventory;
using GarmentsPOS.Domain.People;
using GarmentsPOS.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace GarmentsPOS.Application.Features.Dashboards;

/// <summary>Read-only dashboard figures for roles whose data lives in the business tables.</summary>
public sealed class DashboardService(IApplicationDbContext db, ICurrentUser currentUser, IBusinessCalendar calendar)
{
    public const int DeliveriesShown = 5;

    /// <summary>The inventory dashboard's work list; null without <c>dashboards.inventory</c>.</summary>
    public async Task<InventoryOverview?> GetInventoryOverviewAsync(CancellationToken cancellationToken = default)
    {
        if (!currentUser.HasPermission(Permissions.Dashboards.Inventory))
        {
            return null;
        }

        var today = calendar.Today;
        var receivable = db.PurchaseOrders.AsNoTracking().Where(p => p.Status == PurchaseOrderStatus.Approved
            || p.Status == PurchaseOrderStatus.SupplierConfirmed || p.Status == PurchaseOrderStatus.PartiallyReceived);
        var deliveries = await receivable
            .OrderBy(p => p.ExpectedDeliveryDate == null).ThenBy(p => p.ExpectedDeliveryDate).ThenBy(p => p.Id)
            .Take(DeliveriesShown)
            .Select(p => new
            {
                p.Id, p.PoNumber, p.Supplier!.SupplierName, p.ExpectedDeliveryDate,
                Outstanding = p.Lines.Sum(l => l.QuantityOrdered - l.QuantityReceived),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var rejections = await db.Rejections.AsNoTracking().Where(r => r.QuantityResolved < r.Quantity)
            .Select(r => r.Quantity - r.QuantityResolved).ToListAsync(cancellationToken).ConfigureAwait(false);
        var pendingAdjustments = db.StockAdjustments.AsNoTracking().Where(a => a.Status == StockAdjustmentStatus.PendingApproval);
        var todayUtc = calendar.ToUtcRange(new DateRange(today, today));
        return new InventoryOverview(
            await receivable.CountAsync(cancellationToken).ConfigureAwait(false),
            deliveries.Select(d => new DeliveryRow(d.Id, d.PoNumber, d.SupplierName, d.ExpectedDeliveryDate, d.Outstanding, d.ExpectedDeliveryDate < today)).ToList(),
            rejections.Count,
            rejections.Sum(),
            await pendingAdjustments.CountAsync(cancellationToken).ConfigureAwait(false),
            currentUser.UserId is null ? 0 : await pendingAdjustments.CountAsync(a => a.RequestedById == currentUser.UserId, cancellationToken).ConfigureAwait(false),
            await db.StockTransfers.CountAsync(t => t.CompletedAt >= todayUtc.StartUtc && t.CompletedAt < todayUtc.EndUtcExclusive, cancellationToken).ConfigureAwait(false));
    }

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
