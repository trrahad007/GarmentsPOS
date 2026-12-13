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
