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
