using GarmentsPOS.Domain.Administration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GarmentsPOS.Infrastructure.Persistence.Configurations;

internal sealed class DocumentSequenceConfiguration : IEntityTypeConfiguration<DocumentSequence>
{
    public void Configure(EntityTypeBuilder<DocumentSequence> builder)
    {
        builder.ToTable("DocumentSequences", t => t.HasCheckConstraint("CK_DocumentSequences_NextNumber", "[NextNumber] >= 1"));
        builder.HasIndex(s => new { s.DocumentType, s.Year }).IsUnique();
    }
}
