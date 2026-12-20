namespace EnterpriseContentOrganizerAPI.Mappings
{
    using EnterpriseContentOrganizerAPI.Models;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    public class EnterPriseMapping : IEntityTypeConfiguration<EnterPrise>
    {
        public void Configure(EntityTypeBuilder<EnterPrise> builder)
        {
            builder.ToTable("EnterPrise");

            builder.HasKey(u => u.EnterPriseID);

            builder.Property(u => u.EnterPriseID)
                .HasColumnName("EnterPriseID")
                .ValueGeneratedOnAdd();

            builder.Property(u => u.EnterpriseName);
            builder.Property(u => u.EnterpriseKey);

            builder.Property(u => u.PrimaryAddressLine1);
            builder.Property(u => u.PrimaryAddressLine2);
            builder.Property(u => u.PrimaryCity);
            builder.Property(u => u.PrimaryState);
            builder.Property(u => u.PrimaryZip);

            builder.Property(u => u.BillingAddressLine1);
            builder.Property(u => u.BillingAddressLine2);
            builder.Property(u => u.BillingCity);
            builder.Property(u => u.BillingState);
            builder.Property(u => u.BillingZip);

            builder.Property(u => u.HomePhone);
            builder.Property(u => u.CellPhone);
            builder.Property(u => u.OfficePhone);
            builder.Property(u => u.FaxNumber);

            builder.Property(u => u.EmailAddress);
            builder.Property(u => u.IsActive);
            builder.Property(u => u.CreatedDate);
        }
    }
}
