using EnterpriseContentOrganizerAPI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Mappings
{
    public class LoginAccountMapping : IEntityTypeConfiguration<LoginAccount>
    {
        public void Configure(EntityTypeBuilder<LoginAccount> builder) 
        {
            builder.ToTable("LoginAccount");
            builder.HasKey(u => u.LoginAccountID);
            builder.Property(u => u.LoginAccountID)
                .HasColumnName("LoginAccountID").ValueGeneratedOnAdd();
            builder.Property(u => u.Username);
            builder.Property(u => u.Password).HasMaxLength(500);
            builder.Property(u => u.EmailAddress);
            builder.Property(u => u.DisplayName).HasMaxLength(200);
            // The existing SQL column is BIGINT. Keep the API/model property as string,
            // but convert to/from BIGINT at the EF boundary to avoid GetString(Int32)
            // casting errors when materializing LoginAccount rows.
            builder.Property(u => u.MobileNumber)
                .HasColumnName("mobileNumber")
                .HasConversion<long>(
                    value => long.Parse(value),
                    value => value.ToString());
            builder.Property(u => u.IsActive);
            builder.Property(u => u.IsSpecialUser);
            builder.Property(u => u.IsSuperAdmin).HasDefaultValue(false);
            builder.Property(u => u.CreatedDate);
           
        }
    }
}
