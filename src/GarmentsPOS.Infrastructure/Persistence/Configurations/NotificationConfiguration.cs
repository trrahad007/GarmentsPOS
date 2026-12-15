using GarmentsPOS.Domain.Administration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GarmentsPOS.Infrastructure.Persistence.Configurations;

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.Property(n => n.UserId).HasMaxLength(450).IsRequired();
        builder.Property(n => n.Role).HasMaxLength(50);
        builder.Property(n => n.Title).HasMaxLength(Notification.TitleLength).IsRequired();
        builder.Property(n => n.Message).HasMaxLength(Notification.MessageLength).IsRequired();
        builder.Property(n => n.Link).HasMaxLength(Notification.LinkLength);
        builder.HasIndex(n => new { n.UserId, n.IsRead, n.CreatedAt });
    }
}
