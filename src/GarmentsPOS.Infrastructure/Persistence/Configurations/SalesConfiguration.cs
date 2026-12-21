using GarmentsPOS.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GarmentsPOS.Infrastructure.Persistence.Configurations;

internal sealed class PaymentMethodConfiguration : IEntityTypeConfiguration<PaymentMethod>
{
    public void Configure(EntityTypeBuilder<PaymentMethod> builder)
    {
        builder.ToTable("PaymentMethods");
        builder.Property(p => p.Name).HasMaxLength(PaymentMethod.NameLength).IsRequired();
        builder.Property(p => p.Code).HasMaxLength(PaymentMethod.CodeLength).IsRequired();
        builder.HasIndex(p => p.Code).IsUnique();
        builder.HasIndex(p => p.Name).IsUnique();
    }
}

internal sealed class CashRegisterConfiguration : IEntityTypeConfiguration<CashRegister>
{
    public void Configure(EntityTypeBuilder<CashRegister> builder)
    {
        builder.ToTable("CashRegisters");
        builder.Property(r => r.Name).HasMaxLength(CashRegister.NameLength).IsRequired();
        builder.HasOne(r => r.Warehouse).WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(r => r.Name).IsUnique();
    }
}

internal sealed class CashRegisterSessionConfiguration : IEntityTypeConfiguration<CashRegisterSession>
{
    public void Configure(EntityTypeBuilder<CashRegisterSession> builder)
    {
        builder.ToTable("CashRegisterSessions", t =>
        {
            t.HasCheckConstraint("CK_CashRegisterSessions_OpeningFloat", "[OpeningFloat] >= 0");
            t.HasCheckConstraint("CK_CashRegisterSessions_CountedCash", "[CountedCash] IS NULL OR [CountedCash] >= 0");
            t.HasCheckConstraint("CK_CashRegisterSessions_Closed",
                "[Status] = 'Open' OR ([ClosedAt] IS NOT NULL AND [ExpectedCash] IS NOT NULL AND [CountedCash] IS NOT NULL AND [Variance] IS NOT NULL)");
        });
        builder.Property(s => s.OpeningNotes).HasMaxLength(CashRegisterSession.NotesLength);
        builder.Property(s => s.ClosingNotes).HasMaxLength(CashRegisterSession.NotesLength);
        builder.Property(s => s.ForceCloseReason).HasMaxLength(CashRegisterSession.NotesLength);
        builder.Property(s => s.ClosedById).HasMaxLength(450);
        builder.Property(s => s.Version).IsConcurrencyToken();

        builder.HasOne(s => s.CashRegister).WithMany().HasForeignKey(s => s.CashRegisterId).OnDelete(DeleteBehavior.ClientNoAction);
        // Employees are soft-deletable: optional navigation keeps their sessions visible after removal.
        builder.HasOne(s => s.OpenedByEmployee).WithMany().HasForeignKey(s => s.OpenedByEmployeeId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);

        // One open shift per register and one per employee, enforced by the database even when two tills race.
        builder.HasIndex(s => s.CashRegisterId).IsUnique().HasFilter(CashRegisterSession.OpenStatusFilter).HasDatabaseName("UX_CashRegisterSessions_OpenRegister");
        builder.HasIndex(s => s.OpenedByEmployeeId).IsUnique().HasFilter(CashRegisterSession.OpenStatusFilter).HasDatabaseName("UX_CashRegisterSessions_OpenEmployee");
        builder.HasIndex(s => s.ClosedAt); // employee report: sessions closed in a range (QA-04)
        builder.HasIndex(s => new { s.BusinessDate, s.Status });
    }
}

internal sealed class SaleConfiguration : IEntityTypeConfiguration<Sale>
{
    public void Configure(EntityTypeBuilder<Sale> builder)
    {
        builder.ToTable("Sales", t =>
        {
            t.HasCheckConstraint("CK_Sales_GrandTotal", "[GrandTotal] >= 0");
            t.HasCheckConstraint("CK_Sales_PaidAmount", "[PaidAmount] >= 0");
            t.HasCheckConstraint("CK_Sales_DueAmount", "[DueAmount] >= 0");
            t.HasCheckConstraint("CK_Sales_ChangeGiven", "[ChangeGiven] >= 0");
            t.HasCheckConstraint("CK_Sales_Returned", "[ReturnedAmount] >= 0 AND [DueReducedByReturns] >= 0");
        });
        builder.Property(s => s.InvoiceNumber).HasMaxLength(30).IsRequired();
        builder.Property(s => s.Notes).HasMaxLength(Sale.NotesLength);
        builder.Property(s => s.CancellationReason).HasMaxLength(Sale.NotesLength);
        builder.Property(s => s.DiscountApprovedById).HasMaxLength(450);
        builder.Property(s => s.CancelledById).HasMaxLength(450);
        builder.Property(s => s.Version).IsConcurrencyToken();

        // Customers and employees are soft-deletable: optional navigations keep their sales visible.
        builder.HasOne(s => s.Customer).WithMany().HasForeignKey(s => s.CustomerId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(s => s.Salesperson).WithMany().HasForeignKey(s => s.SalespersonId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(s => s.CashRegisterSession).WithMany().HasForeignKey(s => s.CashRegisterSessionId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(s => s.Warehouse).WithMany().HasForeignKey(s => s.WarehouseId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasMany(s => s.Lines).WithOne(l => l.Sale).HasForeignKey(l => l.SaleId).OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(s => s.InvoiceNumber).IsUnique();
        builder.HasIndex(s => s.IdempotencyKey).IsUnique();
        builder.HasIndex(s => s.CancelledAt); // employee report: cancellations in a range (QA-04)
        builder.HasIndex(s => new { s.BusinessDate, s.Status });
        builder.HasIndex(s => new { s.SalespersonId, s.BusinessDate });
        builder.HasIndex(s => new { s.CustomerId, s.DueAmount });
        builder.HasIndex(s => s.CashRegisterSessionId);
    }
}

internal sealed class SaleLineConfiguration : IEntityTypeConfiguration<SaleLine>
{
    public void Configure(EntityTypeBuilder<SaleLine> builder)
    {
        builder.ToTable("SaleLines", t =>
        {
            t.HasCheckConstraint("CK_SaleLines_Quantity", "[Quantity] > 0");
            t.HasCheckConstraint("CK_SaleLines_Returned", "[QuantityReturned] >= 0 AND [QuantityReturned] <= [Quantity]");
        });
        builder.Property(l => l.NetUnitPrice).HasPrecision(18, 4);
        builder.Property(l => l.UnitCost).HasPrecision(18, 4);
        builder.HasOne(l => l.Variant).WithMany().HasForeignKey(l => l.VariantId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(l => l.VariantId);
    }
}

internal sealed class SalesReturnConfiguration : IEntityTypeConfiguration<SalesReturn>
{
    public void Configure(EntityTypeBuilder<SalesReturn> builder)
    {
        builder.ToTable("SalesReturns", t =>
        {
            t.HasCheckConstraint("CK_SalesReturns_Amounts", "[RefundTotal] >= 0 AND [DueReduced] >= 0 AND [MoneyRefund] >= 0 AND [RefundPaid] >= 0");
            t.HasCheckConstraint("CK_SalesReturns_Rejected", "[Status] <> 'Rejected' OR ([RejectedAt] IS NOT NULL AND [RejectionReason] IS NOT NULL)");
        });
        builder.Property(r => r.ReturnNumber).HasMaxLength(30).IsRequired();
        builder.Property(r => r.Reason).HasMaxLength(SalesReturn.ReasonLength).IsRequired();
        builder.Property(r => r.RejectionReason).HasMaxLength(SalesReturn.ReasonLength);
        builder.Property(r => r.RefundReference).HasMaxLength(100);
        builder.Property(r => r.ProcessedById).HasMaxLength(450);
        builder.Property(r => r.ApprovedById).HasMaxLength(450);
        builder.Property(r => r.RejectedById).HasMaxLength(450);
        builder.Property(r => r.Version).IsConcurrencyToken();

        builder.HasOne(r => r.Sale).WithMany().HasForeignKey(r => r.SaleId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne<Sale>().WithMany().HasForeignKey(r => r.ExchangeSaleId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(r => r.ExchangeSaleId);
        builder.HasOne(r => r.Customer).WithMany().HasForeignKey(r => r.CustomerId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne<GarmentsPOS.Domain.Inventory.Warehouse>().WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne<PaymentMethod>().WithMany().HasForeignKey(r => r.RefundPaymentMethodId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasMany(r => r.Lines).WithOne(l => l.SalesReturn).HasForeignKey(l => l.SalesReturnId).OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(r => r.ReturnNumber).IsUnique();
        builder.HasIndex(r => r.ApprovedAt); // returns counted on their completion day (QA-04)
        builder.HasIndex(r => r.SaleId);
        builder.HasIndex(r => new { r.Status, r.ReturnAt });
    }
}

internal sealed class SalesReturnLineConfiguration : IEntityTypeConfiguration<SalesReturnLine>
{
    public void Configure(EntityTypeBuilder<SalesReturnLine> builder)
    {
        builder.ToTable("SalesReturnLines", t =>
        {
            t.HasCheckConstraint("CK_SalesReturnLines_Quantity", "[Quantity] > 0");
            t.HasCheckConstraint("CK_SalesReturnLines_Refund", "[RefundAmount] >= 0");
            t.HasCheckConstraint("CK_SalesReturnLines_Damaged", "[Condition] <> 'Damaged' OR [RejectionReasonId] IS NOT NULL");
        });
        builder.Property(l => l.UnitCost).HasPrecision(18, 4);
        builder.HasOne(l => l.SaleLine).WithMany().HasForeignKey(l => l.SaleLineId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne<GarmentsPOS.Domain.Catalog.ProductVariant>().WithMany().HasForeignKey(l => l.VariantId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(l => l.RejectionReason).WithMany().HasForeignKey(l => l.RejectionReasonId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(l => l.SaleLineId);
        builder.HasIndex(l => l.VariantId);
    }
}

internal sealed class HeldSaleConfiguration : IEntityTypeConfiguration<HeldSale>
{
    public void Configure(EntityTypeBuilder<HeldSale> builder)
    {
        builder.ToTable("HeldSales");
        builder.Property(h => h.Label).HasMaxLength(HeldSale.LabelLength);
        builder.Property(h => h.InvoiceDiscountKind).HasMaxLength(10);
        builder.HasOne(h => h.Employee).WithMany().HasForeignKey(h => h.EmployeeId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(h => h.Customer).WithMany().HasForeignKey(h => h.CustomerId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasMany(h => h.Lines).WithOne(l => l.HeldSale).HasForeignKey(l => l.HeldSaleId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(h => new { h.EmployeeId, h.HeldAt });
    }
}

internal sealed class HeldSaleLineConfiguration : IEntityTypeConfiguration<HeldSaleLine>
{
    public void Configure(EntityTypeBuilder<HeldSaleLine> builder)
    {
        builder.ToTable("HeldSaleLines", t => t.HasCheckConstraint("CK_HeldSaleLines_Quantity", "[Quantity] > 0"));
        builder.HasOne(l => l.Variant).WithMany().HasForeignKey(l => l.VariantId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(l => l.VariantId);
    }
}
