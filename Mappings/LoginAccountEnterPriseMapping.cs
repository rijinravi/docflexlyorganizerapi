using EnterpriseContentOrganizerAPI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseContentOrganizerAPI.Mappings
{
    
    public class LoginAccountEnterPriseMapping : IEntityTypeConfiguration<LoginAccountEnterPrise>
    {
        public void Configure(EntityTypeBuilder<LoginAccountEnterPrise> builder)
        {
            builder.ToTable("LoginAccountEnterPrise");

            builder.HasKey(x => x.LoginAccountEnterPriseID);

            builder.Property(x => x.LoginAccountEnterPriseID)
                .HasColumnName("LoginAccountEnterPriseID")
                .ValueGeneratedOnAdd();

            builder.Property(x => x.LoginAccountID);
            builder.Property(x => x.EnterPriseID);
            builder.Property(x => x.IsActive);
        }
    }
}
