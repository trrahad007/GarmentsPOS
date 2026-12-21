using GarmentsPOS.Domain.Finance;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GarmentsPOS.Infrastructure.Persistence.Configurations;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("Payments", t =>
        {
            t.HasCheckConstraint("CK_Payments_Amount", "[Amount] > 0");
            t.HasCheckConstraint("CK_Payments_OneParty", "NOT ([CustomerId] IS NOT NULL AND [SupplierId] IS NOT NULL)");
            t.HasCheckConstraint("CK_Payments_Voided", "[Status] <> 'Voided' OR ([VoidedAt] IS NOT NULL AND [VoidReason] IS NOT NULL)");
        });
        builder.Property(p => p.PaymentNumber).HasMaxLength(30).IsRequired();
        builder.Property(p => p.TransactionReference).HasMaxLength(Payment.ReferenceLength);
        builder.Property(p => p.Notes).HasMaxLength(Payment.NotesLength);
        builder.Property(p => p.VoidReason).HasMaxLength(Payment.NotesLength);
        builder.Property(p => p.ReceivedOrPaidById).HasMaxLength(450);
        builder.Property(p => p.VoidedById).HasMaxLength(450);
        builder.Property(p => p.Version).IsConcurrencyToken();

        builder.HasOne(p => p.PaymentMethod).WithMany().HasForeignKey(p => p.PaymentMethodId).OnDelete(DeleteBehavior.ClientNoAction);
        // Customers and suppliers are soft-deletable: optional navigations keep their payments visible.
        builder.HasOne(p => p.Customer).WithMany().HasForeignKey(p => p.CustomerId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(p => p.Supplier).WithMany().HasForeignKey(p => p.SupplierId).IsRequired(false).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(p => p.CashRegisterSession).WithMany().HasForeignKey(p => p.CashRegisterSessionId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasMany(p => p.Allocations).WithOne(a => a.Payment).HasForeignKey(a => a.PaymentId).OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => p.PaymentNumber).IsUnique();
        builder.HasIndex(p => new { p.SupplierId, p.PaidAt });
        builder.HasIndex(p => p.BusinessDate); // date-range reports (QA-04)
        builder.HasIndex(p => new { p.CustomerId, p.PaidAt });
        builder.HasIndex(p => p.CashRegisterSessionId);
        builder.HasIndex(p => new { p.PaymentMethodId, p.TransactionReference });
    }
}

internal sealed class PaymentAllocationConfiguration : IEntityTypeConfiguration<PaymentAllocation>
{
    public void Configure(EntityTypeBuilder<PaymentAllocation> builder)
    {
        builder.ToTable("PaymentAllocations", t =>
        {
            t.HasCheckConstraint("CK_PaymentAllocations_Amount", "[Amount] > 0");
            // Exactly one target. Each new target (sale, sales return, purchase return) joins this list.
            t.HasCheckConstraint("CK_PaymentAllocations_OneTarget",
                "(CASE WHEN [GoodsReceiptId] IS NULL THEN 0 ELSE 1 END) + (CASE WHEN [SaleId] IS NULL THEN 0 ELSE 1 END) + (CASE WHEN [SalesReturnId] IS NULL THEN 0 ELSE 1 END) = 1");
        });
        builder.HasOne(a => a.GoodsReceipt).WithMany().HasForeignKey(a => a.GoodsReceiptId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(a => a.Sale).WithMany().HasForeignKey(a => a.SaleId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(a => a.GoodsReceiptId);
        builder.HasOne(a => a.SalesReturn).WithMany().HasForeignKey(a => a.SalesReturnId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(a => a.SaleId);
        builder.HasIndex(a => a.SalesReturnId);
    }
}

internal sealed class ExpenseCategoryConfiguration : IEntityTypeConfiguration<ExpenseCategory>
{
    public void Configure(EntityTypeBuilder<ExpenseCategory> builder)
    {
        builder.ToTable("ExpenseCategories");
        builder.Property(c => c.Name).HasMaxLength(ExpenseCategory.NameLength).IsRequired();
        builder.HasIndex(c => c.Name).IsUnique();
    }
}

internal sealed class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> builder)
    {
        builder.ToTable("Expenses", t =>
        {
            t.HasCheckConstraint("CK_Expenses_Amount", "[Amount] > 0");
            t.HasCheckConstraint("CK_Expenses_Voided", "[Status] <> 'Voided' OR ([VoidedAt] IS NOT NULL AND [VoidReason] IS NOT NULL)");
        });
        builder.Property(e => e.ExpenseNumber).HasMaxLength(30).IsRequired();
        builder.Property(e => e.Description).HasMaxLength(Expense.DescriptionLength).IsRequired();
        builder.Property(e => e.Reference).HasMaxLength(Expense.ReferenceLength);
        builder.Property(e => e.VoidReason).HasMaxLength(Expense.ReasonLength);
        builder.Property(e => e.RecordedById).HasMaxLength(450);
        builder.Property(e => e.VoidedById).HasMaxLength(450);
        builder.Property(e => e.Version).IsConcurrencyToken();

        builder.HasOne(e => e.ExpenseCategory).WithMany().HasForeignKey(e => e.ExpenseCategoryId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(e => e.PaymentMethod).WithMany().HasForeignKey(e => e.PaymentMethodId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(e => e.CashRegisterSession).WithMany().HasForeignKey(e => e.CashRegisterSessionId).OnDelete(DeleteBehavior.ClientNoAction);

        builder.HasIndex(e => e.ExpenseNumber).IsUnique();
        builder.HasIndex(e => new { e.ExpenseDate, e.Status });
        builder.HasIndex(e => e.ExpenseCategoryId);
        builder.HasIndex(e => e.CashRegisterSessionId);
    }
}
