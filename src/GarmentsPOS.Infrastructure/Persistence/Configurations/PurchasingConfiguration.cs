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
        builder.HasIndex(p => p.OrderDate); // order lists and purchasing report by date (QA-04)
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

internal sealed class GoodsReceiptConfiguration : IEntityTypeConfiguration<GoodsReceipt>
{
    public void Configure(EntityTypeBuilder<GoodsReceipt> builder)
    {
        builder.ToTable("GoodsReceipts", t =>
        {
            t.HasCheckConstraint("CK_GoodsReceipts_AcceptedTotal", "[AcceptedTotal] >= 0");
            t.HasCheckConstraint("CK_GoodsReceipts_PaidAmount", "[PaidAmount] >= 0");
            t.HasCheckConstraint("CK_GoodsReceipts_ReturnedAmount", "[ReturnedAmount] >= 0");
        });
        builder.Property(g => g.Version).IsConcurrencyToken();
        builder.Property(g => g.GrnNumber).HasMaxLength(30).IsRequired();
        builder.Property(g => g.SupplierInvoiceNumber).HasMaxLength(GoodsReceipt.InvoiceNumberLength);
        builder.Property(g => g.Notes).HasMaxLength(GoodsReceipt.NotesLength);
        builder.Property(g => g.ReceivedById).HasMaxLength(450);

        builder.HasOne(g => g.PurchaseOrder).WithMany().HasForeignKey(g => g.PurchaseOrderId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(g => g.Supplier).WithMany().HasForeignKey(g => g.SupplierId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(g => g.Warehouse).WithMany().HasForeignKey(g => g.WarehouseId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasMany(g => g.Lines).WithOne(l => l.GoodsReceipt).HasForeignKey(l => l.GoodsReceiptId).OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(g => g.GrnNumber).IsUnique();
        builder.HasIndex(g => g.PurchaseOrderId);
        builder.HasIndex(g => g.ReceivedAt); // receipts list order and date filter (QA-04)
        builder.HasIndex(g => g.ReceivedOn); // purchasing report (QA-04)
        builder.HasIndex(g => new { g.SupplierId, g.ReceivedAt });
        builder.HasIndex(g => new { g.SupplierId, g.SupplierInvoiceNumber }).IsUnique().HasFilter("[SupplierInvoiceNumber] IS NOT NULL");
    }
}

internal sealed class GoodsReceiptLineConfiguration : IEntityTypeConfiguration<GoodsReceiptLine>
{
    public void Configure(EntityTypeBuilder<GoodsReceiptLine> builder)
    {
        builder.ToTable("GoodsReceiptLines", t =>
        {
            t.HasCheckConstraint("CK_GoodsReceiptLines_Quantities",
                "[QuantityAccepted] >= 0 AND [QuantityRejected] >= 0 AND [QuantityAccepted] + [QuantityRejected] = [QuantityReceived] AND [QuantityReceived] > 0");
            t.HasCheckConstraint("CK_GoodsReceiptLines_Reason", "[QuantityRejected] = 0 OR [RejectionReasonId] IS NOT NULL");
            t.HasCheckConstraint("CK_GoodsReceiptLines_UnitCost", "[UnitCost] >= 0");
        });
        builder.Property(l => l.UnitCost).HasPrecision(18, 4);
        builder.Property(l => l.InspectionNotes).HasMaxLength(GoodsReceiptLine.NotesLength);
        builder.HasOne(l => l.PurchaseOrderLine).WithMany().HasForeignKey(l => l.PurchaseOrderLineId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(l => l.Variant).WithMany().HasForeignKey(l => l.VariantId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(l => l.RejectionReason).WithMany().HasForeignKey(l => l.RejectionReasonId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(l => l.PurchaseOrderLineId);
        builder.HasIndex(l => l.VariantId);
    }
}

internal sealed class PurchaseReturnConfiguration : IEntityTypeConfiguration<PurchaseReturn>
{
    public void Configure(EntityTypeBuilder<PurchaseReturn> builder)
    {
        builder.ToTable("PurchaseReturns", t =>
        {
            t.HasCheckConstraint("CK_PurchaseReturns_Credit", "[CreditAmount] >= 0");
            t.HasCheckConstraint("CK_PurchaseReturns_Rejected", "[Status] <> 'Rejected' OR ([RejectedAt] IS NOT NULL AND [RejectionReason] IS NOT NULL)");
        });
        builder.Property(r => r.ReturnNumber).HasMaxLength(30).IsRequired();
        builder.Property(r => r.Reason).HasMaxLength(PurchaseReturn.ReasonLength).IsRequired();
        builder.Property(r => r.RejectionReason).HasMaxLength(PurchaseReturn.ReasonLength);
        builder.Property(r => r.DispatchReference).HasMaxLength(PurchaseReturn.ReferenceLength);
        builder.Property(r => r.RequestedById).HasMaxLength(450);
        builder.Property(r => r.ApprovedById).HasMaxLength(450);
        builder.Property(r => r.RejectedById).HasMaxLength(450);
        builder.Property(r => r.DispatchedById).HasMaxLength(450);
        builder.Property(r => r.Version).IsConcurrencyToken();
        builder.HasOne(r => r.GoodsReceipt).WithMany().HasForeignKey(r => r.GoodsReceiptId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(r => r.Supplier).WithMany().HasForeignKey(r => r.SupplierId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne<GarmentsPOS.Domain.Inventory.Warehouse>().WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasMany(r => r.Lines).WithOne(l => l.PurchaseReturn).HasForeignKey(l => l.PurchaseReturnId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(r => r.ReturnNumber).IsUnique();
        builder.HasIndex(r => r.GoodsReceiptId);
        builder.HasIndex(r => r.ApprovedAt); // purchasing report by approval day (QA-04)
        builder.HasIndex(r => new { r.SupplierId, r.Status });
    }
}

internal sealed class PurchaseReturnLineConfiguration : IEntityTypeConfiguration<PurchaseReturnLine>
{
    public void Configure(EntityTypeBuilder<PurchaseReturnLine> builder)
    {
        builder.ToTable("PurchaseReturnLines", t => t.HasCheckConstraint("CK_PurchaseReturnLines_Quantity", "[Quantity] > 0"));
        builder.Property(l => l.UnitCost).HasPrecision(18, 4);
        builder.Ignore(l => l.FromStock);
        builder.HasOne(l => l.GoodsReceiptLine).WithMany().HasForeignKey(l => l.GoodsReceiptLineId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne<GarmentsPOS.Domain.Catalog.ProductVariant>().WithMany().HasForeignKey(l => l.VariantId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(l => l.Rejection).WithMany().HasForeignKey(l => l.RejectionId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(l => l.GoodsReceiptLineId);
        builder.HasIndex(l => l.RejectionId);
    }
}
