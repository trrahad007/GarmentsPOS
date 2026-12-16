using GarmentsPOS.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GarmentsPOS.Infrastructure.Persistence.Configurations;

internal sealed class PurchaseOrderConfiguration : IEntityTypeConfiguration<PurchaseOrder>
{
    public void Configure(EntityTypeBuilder<PurchaseOrder> builder)
    {
        builder.ToTable("PurchaseOrders", t =>
        {
            t.HasCheckConstraint("CK_PurchaseOrders_Subtotal", "[Subtotal] >= 0");
            t.HasCheckConstraint("CK_PurchaseOrders_TotalAmount", "[TotalAmount] >= 0");
        });
        builder.Property(p => p.PoNumber).HasMaxLength(30).IsRequired();
        builder.Property(p => p.Notes).HasMaxLength(PurchaseOrder.NotesLength);
        builder.Property(p => p.ApprovalNote).HasMaxLength(PurchaseOrder.ReasonLength);
        builder.Property(p => p.SupplierRejectionReason).HasMaxLength(PurchaseOrder.ReasonLength);
        builder.Property(p => p.SubmittedById).HasMaxLength(450);
        builder.Property(p => p.SupplierRespondedById).HasMaxLength(450);
        builder.Property(p => p.ApprovedById).HasMaxLength(450);
        builder.Property(p => p.RejectedById).HasMaxLength(450);
        builder.Property(p => p.CancelledById).HasMaxLength(450);
        builder.Property(p => p.ClosedById).HasMaxLength(450);
        builder.Property(p => p.CancellationReason).HasMaxLength(PurchaseOrder.ReasonLength);
        builder.Property(p => p.CloseReason).HasMaxLength(PurchaseOrder.ReasonLength);
        builder.Property(p => p.Version).IsConcurrencyToken();

        // Suppliers are soft-deletable: optional navigation keeps EF from hiding or severing orders of removed suppliers.
        builder.HasOne(p => p.Supplier).WithMany().HasForeignKey(p => p.SupplierId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(p => p.Warehouse).WithMany().HasForeignKey(p => p.WarehouseId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasMany(p => p.Lines).WithOne(l => l.PurchaseOrder).HasForeignKey(l => l.PurchaseOrderId).OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => p.PoNumber).IsUnique();
        builder.HasIndex(p => new { p.SupplierId, p.Status });
        builder.HasIndex(p => new { p.Status, p.ExpectedDeliveryDate });
    }
}

internal sealed class PurchaseOrderLineConfiguration : IEntityTypeConfiguration<PurchaseOrderLine>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderLine> builder)
    {
        builder.ToTable("PurchaseOrderLines", t =>
        {
            t.HasCheckConstraint("CK_PurchaseOrderLines_QuantityOrdered", "[QuantityOrdered] > 0");
            t.HasCheckConstraint("CK_PurchaseOrderLines_UnitCost", "[UnitCost] >= 0");
            t.HasCheckConstraint("CK_PurchaseOrderLines_Received", "[QuantityReceived] >= 0 AND [QuantityReceived] <= [QuantityOrdered]");
            t.HasCheckConstraint("CK_PurchaseOrderLines_Accepted", "[QuantityAccepted] >= 0 AND [QuantityAccepted] <= [QuantityReceived]");
        });
        builder.Property(l => l.UnitCost).HasPrecision(18, 4);
        builder.HasOne(l => l.Variant).WithMany().HasForeignKey(l => l.VariantId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(l => new { l.PurchaseOrderId, l.VariantId }).IsUnique();
        builder.HasIndex(l => l.VariantId);
    }
}
