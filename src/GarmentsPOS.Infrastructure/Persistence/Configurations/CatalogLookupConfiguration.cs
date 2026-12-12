using GarmentsPOS.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GarmentsPOS.Infrastructure.Persistence.Configurations;

internal sealed class ItemGroupConfiguration : IEntityTypeConfiguration<ItemGroup>
{
    public void Configure(EntityTypeBuilder<ItemGroup> builder)
    {
        builder.ToTable("ItemGroups");
        builder.Property(g => g.Name).HasMaxLength(CatalogLimits.NameLength).IsRequired();
        builder.Property(g => g.Description).HasMaxLength(CatalogLimits.DescriptionLength);
        builder.HasIndex(g => g.Name).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("Categories");
        builder.Property(c => c.Name).HasMaxLength(CatalogLimits.NameLength).IsRequired();
        builder.Property(c => c.Description).HasMaxLength(CatalogLimits.DescriptionLength);
        builder.HasOne(c => c.ItemGroup)
            .WithMany(g => g.Categories)
            .HasForeignKey(c => c.ItemGroupId)
            // Groups are soft-deleted: EF must never touch tracked categories when a group is removed;
            // the database still refuses a real delete (NO ACTION).
            .OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasIndex(c => new { c.ItemGroupId, c.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class BrandConfiguration : IEntityTypeConfiguration<Brand>
{
    public void Configure(EntityTypeBuilder<Brand> builder)
    {
        builder.ToTable("Brands");
        builder.Property(b => b.Name).HasMaxLength(CatalogLimits.NameLength).IsRequired();
        builder.HasIndex(b => b.Name).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class SizeConfiguration : IEntityTypeConfiguration<Size>
{
    public void Configure(EntityTypeBuilder<Size> builder)
    {
        builder.ToTable("Sizes");
        builder.Property(s => s.Name).HasMaxLength(CatalogLimits.SizeNameLength).IsRequired();
        builder.HasIndex(s => new { s.SizeGroup, s.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasIndex(s => new { s.SizeGroup, s.SortOrder });
    }
}

internal sealed class ColorConfiguration : IEntityTypeConfiguration<Color>
{
    public void Configure(EntityTypeBuilder<Color> builder)
    {
        builder.ToTable("Colors"); // #RRGGBB format is validated by CatalogSetupService (portable across providers)
        builder.Property(c => c.Name).HasMaxLength(CatalogLimits.ColorNameLength).IsRequired();
        builder.Property(c => c.HexCode).HasMaxLength(7).IsFixedLength();
        builder.HasIndex(c => c.Name).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}
