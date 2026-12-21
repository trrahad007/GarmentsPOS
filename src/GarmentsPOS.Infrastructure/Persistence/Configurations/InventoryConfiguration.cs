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
        builder.HasIndex(t => t.OccurredAt); // movements in a date range across all items (QA-04)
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

internal sealed class StockAdjustmentConfiguration : IEntityTypeConfiguration<StockAdjustment>
{
    public void Configure(EntityTypeBuilder<StockAdjustment> builder)
    {
        builder.ToTable("StockAdjustments", t =>
            t.HasCheckConstraint("CK_StockAdjustments_Rejected", "[Status] <> 'Rejected' OR ([RejectedAt] IS NOT NULL AND [RejectionNote] IS NOT NULL)"));
        builder.Property(a => a.AdjustmentNumber).HasMaxLength(30).IsRequired();
        builder.Property(a => a.Notes).HasMaxLength(StockAdjustment.NotesLength).IsRequired();
        builder.Property(a => a.RejectionNote).HasMaxLength(StockAdjustment.NotesLength);
        builder.Property(a => a.RequestedById).HasMaxLength(450);
        builder.Property(a => a.ApprovedById).HasMaxLength(450);
        builder.Property(a => a.RejectedById).HasMaxLength(450);
        builder.Property(a => a.Version).IsConcurrencyToken();
        builder.HasOne(a => a.Warehouse).WithMany().HasForeignKey(a => a.WarehouseId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(a => a.RejectionReason).WithMany().HasForeignKey(a => a.RejectionReasonId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasMany(a => a.Lines).WithOne(l => l.StockAdjustment).HasForeignKey(l => l.StockAdjustmentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(a => a.AdjustmentNumber).IsUnique();
        builder.HasIndex(a => new { a.Status, a.RequestedAt });
        builder.HasIndex(a => a.ApprovedAt); // profit and loss: adjustments approved in a range (QA-04)
    }
}

internal sealed class StockAdjustmentLineConfiguration : IEntityTypeConfiguration<StockAdjustmentLine>
{
    public void Configure(EntityTypeBuilder<StockAdjustmentLine> builder)
    {
        builder.ToTable("StockAdjustmentLines", t => t.HasCheckConstraint("CK_StockAdjustmentLines_Quantity", "[QuantityChange] <> 0"));
        builder.Property(l => l.UnitCost).HasPrecision(18, 4);
        builder.HasOne(l => l.Variant).WithMany().HasForeignKey(l => l.VariantId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(l => new { l.StockAdjustmentId, l.VariantId }).IsUnique();
        builder.HasIndex(l => l.VariantId);
    }
}

internal sealed class StockTransferConfiguration : IEntityTypeConfiguration<StockTransfer>
{
    public void Configure(EntityTypeBuilder<StockTransfer> builder)
    {
        builder.ToTable("StockTransfers", t => t.HasCheckConstraint("CK_StockTransfers_Warehouses", "[FromWarehouseId] <> [ToWarehouseId]"));
        builder.Property(t => t.TransferNumber).HasMaxLength(30).IsRequired();
        builder.Property(t => t.Notes).HasMaxLength(StockTransfer.NotesLength);
        builder.Property(t => t.CompletedById).HasMaxLength(450);
        builder.HasOne(t => t.FromWarehouse).WithMany().HasForeignKey(t => t.FromWarehouseId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(t => t.ToWarehouse).WithMany().HasForeignKey(t => t.ToWarehouseId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne<StockTransfer>().WithMany().HasForeignKey(t => t.ReversesTransferId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasMany(t => t.Lines).WithOne(l => l.StockTransfer).HasForeignKey(l => l.StockTransferId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(t => t.TransferNumber).IsUnique();
        builder.HasIndex(t => t.CompletedAt);
        builder.HasIndex(t => t.ReversesTransferId);
    }
}

internal sealed class StockTransferLineConfiguration : IEntityTypeConfiguration<StockTransferLine>
{
    public void Configure(EntityTypeBuilder<StockTransferLine> builder)
    {
        builder.ToTable("StockTransferLines", t => t.HasCheckConstraint("CK_StockTransferLines_Quantity", "[Quantity] > 0"));
        builder.Property(l => l.UnitCost).HasPrecision(18, 4);
        builder.HasOne(l => l.Variant).WithMany().HasForeignKey(l => l.VariantId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(l => new { l.StockTransferId, l.VariantId }).IsUnique();
        builder.HasIndex(l => l.VariantId);
    }
}
