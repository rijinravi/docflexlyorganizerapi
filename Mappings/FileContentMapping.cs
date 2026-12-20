using EnterpriseContentOrganizerAPI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseContentOrganizerAPI.Mappings
{
    public class FileContentMapping : IEntityTypeConfiguration<FileContent>
    {
        public void Configure(EntityTypeBuilder<FileContent> builder)
        {
            builder.ToTable("FileContent");

            builder.HasKey(u => u.FileContentID);

            builder.Property(u => u.FileContentID)
                   .HasColumnName("FileContentID")
                   .ValueGeneratedOnAdd();

            builder.Property(u => u.FileTitle);

            // Maps FileContentData property to SQL column FileContent
            builder.Property(u => u.FileContentData)
                   .HasColumnName("FileContent");

            builder.Property(u => u.FilePath);

            builder.Property(u => u.StorageKey).HasColumnName("StorageKey").HasMaxLength(1024);

            builder.Property(u => u.FilePageCount);

            builder.Property(u => u.FileStatus);

            builder.Property(u => u.IsDeleted);

            builder.Property(u => u.FileSize);

            builder.Property(u => u.Createdby);

            builder.Property(u => u.CreatedDate);

            builder.Property(u => u.DepartmentId);
        }
    }
}