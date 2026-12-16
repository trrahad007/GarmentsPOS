using GarmentsPOS.Domain.People;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GarmentsPOS.Infrastructure.Persistence.Configurations;

internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> builder)
    {
        builder.ToTable("Employees");

        builder.Property(e => e.EmployeeCode).HasMaxLength(20).IsRequired();
        builder.Property(e => e.FullName).HasMaxLength(150).IsRequired();
        builder.Property(e => e.Phone).HasMaxLength(20);
        builder.Property(e => e.Email).HasMaxLength(256);
        builder.Property(e => e.Address).HasMaxLength(500);
        builder.Property(e => e.Designation).HasMaxLength(100).IsRequired();
        builder.Property(e => e.NationalId).HasMaxLength(30);

        builder.HasIndex(e => e.EmployeeCode).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasIndex(e => e.FullName);
    }
}

internal sealed class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> builder)
    {
        builder.ToTable("Suppliers", t => t.HasCheckConstraint("CK_Suppliers_PaymentTermsDays", "[PaymentTermsDays] >= 0"));

        builder.Property(s => s.SupplierCode).HasMaxLength(20).IsRequired();
        builder.Property(s => s.SupplierName).HasMaxLength(150).IsRequired();
        builder.Property(s => s.CompanyName).HasMaxLength(150);
        builder.Property(s => s.ContactPerson).HasMaxLength(150);
        builder.Property(s => s.Phone).HasMaxLength(20);
        builder.Property(s => s.Email).HasMaxLength(256);
        builder.Property(s => s.Address).HasMaxLength(500);

        builder.HasIndex(s => s.SupplierCode).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasIndex(s => s.SupplierName);
    }
}

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customers", t => t.HasCheckConstraint("CK_Customers_CreditLimit", "[CreditLimit] >= 0"));

        builder.Property(c => c.CustomerCode).HasMaxLength(20).IsRequired();
        builder.Property(c => c.FullName).HasMaxLength(150).IsRequired();
        builder.Property(c => c.Phone).HasMaxLength(20);
        builder.Property(c => c.PhoneKey).HasMaxLength(20);
        builder.Property(c => c.Email).HasMaxLength(256);
        builder.Property(c => c.Address).HasMaxLength(500);

        builder.HasIndex(c => c.CustomerCode).IsUnique().HasFilter("[IsDeleted] = 0");
        // One current customer per phone number; removed customers free their number.
        builder.HasIndex(c => c.PhoneKey).IsUnique().HasFilter("[IsDeleted] = 0 AND [PhoneKey] IS NOT NULL");
        builder.HasIndex(c => c.FullName);
    }
}
