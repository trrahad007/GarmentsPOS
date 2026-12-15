using GarmentsPOS.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GarmentsPOS.Infrastructure.Persistence.Configurations;

internal sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.ToTable("AspNetUsers", t => t.HasCheckConstraint(
            "CK_AspNetUsers_EmployeeOrSupplier",
            "NOT ([EmployeeId] IS NOT NULL AND [SupplierId] IS NOT NULL)"));

        builder.Property(u => u.FullName).HasMaxLength(150).IsRequired();

        builder.HasOne(u => u.Employee)
            .WithMany()
            .HasForeignKey(u => u.EmployeeId)
            .OnDelete(DeleteBehavior.ClientNoAction);

        builder.HasOne(u => u.Supplier)
            .WithMany()
            .HasForeignKey(u => u.SupplierId)
            .OnDelete(DeleteBehavior.ClientNoAction);

        // ClientNoAction, not Restrict: employees and suppliers are soft-deleted, and with Restrict EF would clear
        // SupplierId/EmployeeId on loaded logins when the parent is "removed", turning a portal login into a staff one.

        // An employee has at most one login; a supplier may have several.
        builder.HasIndex(u => u.EmployeeId).IsUnique().HasFilter("[EmployeeId] IS NOT NULL");
        builder.HasIndex(u => u.SupplierId);
    }
}

internal sealed class ApplicationRoleConfiguration : IEntityTypeConfiguration<ApplicationRole>
{
    public void Configure(EntityTypeBuilder<ApplicationRole> builder)
    {
        builder.Property(r => r.Description).HasMaxLength(256);
    }
}
