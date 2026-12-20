using EnterpriseContentOrganizerAPI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseContentOrganizerAPI.Mappings
{
    public class DocumentSearchHistoryMapping : IEntityTypeConfiguration<DocumentSearchHistory>
    {
        public void Configure(EntityTypeBuilder<DocumentSearchHistory> builder)
        {
            builder.ToTable("DocumentSearchHistory");
            builder.HasKey(x => x.SearchHistoryID);
            builder.Property(x => x.SearchHistoryID).HasColumnName("SearchHistoryID").ValueGeneratedOnAdd();
            builder.Property(x => x.EnterpriseID).HasColumnName("EnterpriseID");
            builder.Property(x => x.DepartmentID).HasColumnName("DepartmentID");
            builder.Property(x => x.UserID).HasColumnName("UserID");
            builder.Property(x => x.SearchTerm).HasColumnName("SearchTerm").HasMaxLength(500);
            builder.Property(x => x.SearchType).HasColumnName("SearchType").HasMaxLength(20);
            builder.Property(x => x.ResultCount).HasColumnName("ResultCount");
            builder.Property(x => x.IsSuccessful).HasColumnName("IsSuccessful");
            builder.Property(x => x.SearchDate).HasColumnName("SearchDate");
        }
    }
}
