namespace EnterpriseContentOrganizerAPI.Mappings
{
    using EnterpriseContentOrganizerAPI.Models;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    public class DepartmentMapping : IEntityTypeConfiguration<Department>
    {
        public void Configure(EntityTypeBuilder<Department> builder)
        {
            builder.ToTable("Department");

            builder.HasKey(u => u.DepartmenId);

            builder.Property(u => u.DepartmenId)
                .HasColumnName("DepartmenId")
                .ValueGeneratedOnAdd();

            builder.Property(u => u.EnterpriseId);
            builder.Property(u => u.DepartmentName);
            builder.Property(u => u.DepartmentColor);
            builder.Property(u => u.Isactive);
            builder.Property(u => u.CreatedDate);
        }
    }
}
