using EnterpriseContentOrganizerAPI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseContentOrganizerAPI.Mappings
{
    public class DocumentContentIndexMapping : IEntityTypeConfiguration<DocumentContentIndex>
    {
        public void Configure(EntityTypeBuilder<DocumentContentIndex> builder)
        {
            builder.ToTable("DocumentContentIndex");
            builder.HasKey(x => x.DocumentContentIndexID);
            builder.Property(x => x.DocumentContentIndexID).ValueGeneratedOnAdd();
            builder.Property(x => x.ContentType).HasMaxLength(20).IsRequired();
            builder.Property(x => x.Location).HasMaxLength(255);
            builder.Property(x => x.ExtractedText).HasColumnType("nvarchar(max)").IsRequired();
            builder.Property(x => x.IndexedDate).IsRequired();
            builder.HasIndex(x => x.FileContentID);
            builder.HasIndex(x => x.DepartmentId);
        }
    }
}
