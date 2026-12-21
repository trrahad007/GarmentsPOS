using GarmentsPOS.Domain.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GarmentsPOS.Infrastructure.Persistence.Configurations;

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Products", t => t.HasCheckConstraint("CK_Products_DefaultSellingPrice", "[DefaultSellingPrice] >= 0"));
        builder.Property(p => p.Name).HasMaxLength(150).IsRequired();
        builder.Property(p => p.StyleCode).HasMaxLength(ProductCodes.StyleCodeLength).IsRequired();
        builder.Property(p => p.Description).HasMaxLength(1000);

        builder.HasOne(p => p.Category).WithMany().HasForeignKey(p => p.CategoryId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(p => p.Brand).WithMany().HasForeignKey(p => p.BrandId).OnDelete(DeleteBehavior.ClientNoAction);

        // Style codes stay unique even after a product is removed, because they are embedded in SKUs.
        builder.HasIndex(p => p.StyleCode).IsUnique();
        builder.HasIndex(p => p.Name);
    }
}

internal sealed class ProductVariantConfiguration : IEntityTypeConfiguration<ProductVariant>
{
    public void Configure(EntityTypeBuilder<ProductVariant> builder)
    {
        builder.ToTable("ProductVariants", t =>
        {
            t.HasCheckConstraint("CK_ProductVariants_SellingPrice", "[SellingPrice] >= 0");
            t.HasCheckConstraint("CK_ProductVariants_ReorderLevel", "[ReorderLevel] >= 0");
        });
        builder.Property(v => v.Sku).HasMaxLength(ProductCodes.SkuLength).IsRequired();
        builder.Property(v => v.Barcode).HasMaxLength(ProductCodes.BarcodeLength);
        builder.Property(v => v.AverageCost).HasPrecision(18, 4);
        builder.Property(v => v.Version).IsConcurrencyToken();

        builder.HasOne(v => v.Product).WithMany(p => p.Variants).HasForeignKey(v => v.ProductId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(v => v.Size).WithMany().HasForeignKey(v => v.SizeId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(v => v.Color).WithMany().HasForeignKey(v => v.ColorId).OnDelete(DeleteBehavior.ClientNoAction);

        // SKUs and barcodes never repeat, not even with removed variants, so a scan always means one item in history.
        builder.HasIndex(v => v.Sku).IsUnique();
        builder.HasIndex(v => v.Barcode).IsUnique().HasFilter("[Barcode] IS NOT NULL");
        builder.HasIndex(v => new { v.ProductId, v.SizeId, v.ColorId }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class ProductImageConfiguration : IEntityTypeConfiguration<ProductImage>
{
    public void Configure(EntityTypeBuilder<ProductImage> builder)
    {
        builder.ToTable("ProductImages");
        builder.Property(i => i.FilePath).HasMaxLength(ProductImage.FilePathLength).IsRequired();

        // Products are only ever soft-deleted, so their images stay with them; ClientNoAction keeps EF from
        // touching loaded images when a product is "removed" (CLAUDE.md, soft-deletable parents).
        builder.HasOne(i => i.Product).WithMany(p => p.Images).HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne(i => i.Color).WithMany().HasForeignKey(i => i.ColorId).OnDelete(DeleteBehavior.ClientNoAction);

        builder.HasIndex(i => new { i.ProductId, i.SortOrder });
        builder.HasIndex(i => i.FilePath).IsUnique();
    }
}
