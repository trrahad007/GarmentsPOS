using GarmentsPOS.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GarmentsPOS.Infrastructure.Persistence.Configurations;

internal sealed class WarehouseConfiguration : IEntityTypeConfiguration<Warehouse>
{
    public void Configure(EntityTypeBuilder<Warehouse> builder)
    {
        builder.Property(w => w.Code).HasMaxLength(Warehouse.CodeLength).IsRequired();
        builder.Property(w => w.Name).HasMaxLength(Warehouse.NameLength).IsRequired();
        builder.Property(w => w.Location).HasMaxLength(Warehouse.LocationLength);
        builder.HasIndex(w => w.Code).IsUnique();
        builder.HasIndex(w => w.Name).IsUnique();
        builder.HasIndex(w => w.IsDefault).IsUnique().HasFilter("[IsDefault] = 1");
    }
}

internal sealed class StockBalanceConfiguration : IEntityTypeConfiguration<StockBalance>
{
    public void Configure(EntityTypeBuilder<StockBalance> builder)
    {
        builder.ToTable("StockBalances", t => t.HasCheckConstraint("CK_StockBalances_QuantityOnHand", "[QuantityOnHand] >= 0"));
        builder.HasOne(b => b.Variant).WithMany().HasForeignKey(b => b.VariantId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(b => b.Warehouse).WithMany().HasForeignKey(b => b.WarehouseId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(b => new { b.VariantId, b.WarehouseId }).IsUnique();
        builder.HasIndex(b => new { b.WarehouseId, b.VariantId });
    }
}

internal sealed class StockTransactionConfiguration : IEntityTypeConfiguration<StockTransaction>
{
    public void Configure(EntityTypeBuilder<StockTransaction> builder)
    {
        builder.ToTable("StockTransactions", t => t.HasCheckConstraint("CK_StockTransactions_QuantityChange", "[QuantityChange] <> 0"));
        builder.Property(t => t.UnitCost).HasPrecision(18, 4);
        builder.Property(t => t.Notes).HasMaxLength(StockTransaction.NotesLength);
        builder.Property(t => t.CreatedById).HasMaxLength(450);
        builder.HasOne(t => t.Variant).WithMany().HasForeignKey(t => t.VariantId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(t => t.Warehouse).WithMany().HasForeignKey(t => t.WarehouseId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(t => new { t.VariantId, t.WarehouseId, t.OccurredAt });
        builder.HasIndex(t => new { t.SourceType, t.SourceId });
    }
}

internal sealed class RejectionReasonConfiguration : IEntityTypeConfiguration<RejectionReason>
{
    public void Configure(EntityTypeBuilder<RejectionReason> builder)
    {
        builder.ToTable("RejectionReasons");
        builder.Property(r => r.Name).HasMaxLength(RejectionReason.NameLength).IsRequired();
        builder.HasIndex(r => r.Name).IsUnique();
    }
}

internal sealed class RejectionConfiguration : IEntityTypeConfiguration<Rejection>
{
    public void Configure(EntityTypeBuilder<Rejection> builder)
    {
        builder.ToTable("Rejections", t =>
        {
            t.HasCheckConstraint("CK_Rejections_Quantity", "[Quantity] > 0");
            t.HasCheckConstraint("CK_Rejections_Resolved", "[QuantityResolved] >= 0 AND [QuantityResolved] <= [Quantity]");
        });
        builder.Property(r => r.Notes).HasMaxLength(Rejection.NotesLength);
        builder.HasOne(r => r.Variant).WithMany().HasForeignKey(r => r.VariantId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(r => r.Warehouse).WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(r => r.RejectionReason).WithMany().HasForeignKey(r => r.RejectionReasonId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(r => r.Disposition);
        builder.HasIndex(r => new { r.SourceType, r.SourceId });
        builder.HasIndex(r => r.VariantId);
        builder.Property(r => r.Version).IsConcurrencyToken();
        builder.Ignore(r => r.Outstanding);
        builder.HasMany(r => r.Resolutions).WithOne(x => x.Rejection).HasForeignKey(x => x.RejectionId).OnDelete(DeleteBehavior.ClientNoAction);
    }
}

internal sealed class RejectionResolutionConfiguration : IEntityTypeConfiguration<RejectionResolution>
{
    public void Configure(EntityTypeBuilder<RejectionResolution> builder)
    {
        builder.ToTable("RejectionResolutions", t =>
        {
            t.HasCheckConstraint("CK_RejectionResolutions_Quantity", "[Quantity] > 0");
            t.HasCheckConstraint("CK_RejectionResolutions_Disposition", "[Disposition] <> 'Pending'");
        });
        builder.Property(r => r.UnitCost).HasPrecision(18, 4);
        builder.Property(r => r.Notes).HasMaxLength(RejectionResolution.NotesLength);
        builder.Property(r => r.ResolvedById).HasMaxLength(450);
        builder.HasIndex(r => new { r.Disposition, r.ResolvedAt });
    }
}
