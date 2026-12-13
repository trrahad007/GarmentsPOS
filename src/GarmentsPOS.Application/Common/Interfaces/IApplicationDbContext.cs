using GarmentsPOS.Domain.Administration;
using GarmentsPOS.Domain.Catalog;
using GarmentsPOS.Domain.People;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace GarmentsPOS.Application.Common.Interfaces;

/// <summary>
/// The database as seen by Application services. EF Core already provides the unit of work and
/// repository behaviour, so services query these sets directly (see docs/PROJECT_ARCHITECTURE.md, D3).
/// </summary>
public interface IApplicationDbContext
{
    DbSet<AuditLog> AuditLogs { get; }

    DbSet<Setting> Settings { get; }

    DbSet<UserActivityLog> UserActivityLogs { get; }

    DbSet<DocumentSequence> DocumentSequences { get; }

    DbSet<ItemGroup> ItemGroups { get; }

    DbSet<Category> Categories { get; }

    DbSet<Brand> Brands { get; }

    DbSet<Size> Sizes { get; }

    DbSet<Color> Colors { get; }

    DbSet<Product> Products { get; }

    DbSet<ProductVariant> ProductVariants { get; }

    DbSet<Employee> Employees { get; }

    DbSet<Supplier> Suppliers { get; }

    /// <summary>Used by services to open a transaction around multi-table stock and money writes.</summary>
    DatabaseFacade Database { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
