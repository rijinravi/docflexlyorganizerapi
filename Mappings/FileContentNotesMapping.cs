using EnterpriseContentOrganizerAPI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseContentOrganizerAPI.Mappings
{
    public class FileContentNotesMapping : IEntityTypeConfiguration<FileContentNotes>
    {
        public void Configure(EntityTypeBuilder<FileContentNotes> builder)
        {
            builder.ToTable("FileContentNotes");

            builder.HasKey(u => u.FileContentNotesID);

            builder.Property(u => u.FileContentNotesID)
                   .HasColumnName("FileContentNotesID")
                   .ValueGeneratedOnAdd();

            builder.Property(u => u.FileContentID);

            builder.Property(u => u.FileNotes);

            builder.Property(u => u.CreatedBy).HasMaxLength(200);
            builder.Property(u => u.CreatedByLoginAccountID);
            builder.Property(u => u.IsDeleted).HasDefaultValue(false);
            builder.Property(u => u.DeletedByLoginAccountID);
            builder.Property(u => u.DeletedDate);

            builder.Property(u => u.CreateDate);

            builder.HasOne<FileContent>()
       .WithMany()
       .HasForeignKey(x => x.FileContentID)
       .OnDelete(DeleteBehavior.Cascade);
        }

    }
}