using EnterpriseContentOrganizerAPI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseContentOrganizerAPI.Mappings
{
    public class LoginAccountDepartmentMapping : IEntityTypeConfiguration<LoginAccountDepartment>
    {
        public void Configure(EntityTypeBuilder<LoginAccountDepartment> builder)
        {
            builder.ToTable("LoginAccountDepartment");

            builder.HasKey(x => x.LoginAccountDepartmentID);

            builder.Property(x => x.LoginAccountDepartmentID)
                .HasColumnName("LoginAccountDepartmentID")
                .ValueGeneratedOnAdd();

            builder.Property(x => x.LoginAccountID);
            builder.Property(x => x.DepartmentID);
            builder.Property(x => x.IsActive);
        }
    }
}
