
namespace EnterpriseContentOrganizerAPI.Mappings
{
    using EnterpriseContentOrganizerAPI.Models;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    public class EnterPriseMeetingMapping : IEntityTypeConfiguration<EnterPriseMeeting>
    {
        public void Configure(EntityTypeBuilder<EnterPriseMeeting> builder)
        {
            builder.ToTable("EnetrpriseMeeting");

            builder.HasKey(u => u.Id);

            builder.Property(u => u.Id)
                .HasColumnName("Id")
                .ValueGeneratedOnAdd();

            builder.Property(u => u.EnterPriseId);
            builder.Property(u => u.Title);
            builder.Property(u => u.Description);
            builder.Property(u => u.VideoUrl);
            builder.Property(u => u.IsAvailable);
            builder.Property(u => u.MeetingDate);
            builder.Property(u => u.CreatedDate);
        }
    }
}