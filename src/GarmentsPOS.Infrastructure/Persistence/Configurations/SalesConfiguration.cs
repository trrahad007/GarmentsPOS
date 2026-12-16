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
