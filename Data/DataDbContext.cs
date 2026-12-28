using EnterpriseContentOrganizerAPI.Mappings;
using EnterpriseContentOrganizerAPI.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Data
{
    public class DataDbContext : DbContext
    {
        public DataDbContext(DbContextOptions<DataDbContext> options)
       : base(options)
        {
        }

        public DbSet<LoginAccount> loginAccount { get; set; }
       public DbSet<TeamViewAsAudit> TeamViewAsAudits { get; set; }
        public DbSet<AuditLog> AuditLogs { get; set; }

        public DbSet<FileContent> FileContent { get; set; }

        public DbSet<FileContentNotes> FileContentNotes { get; set; }
        public DbSet<DocumentVersion> DocumentVersions { get; set; }

        public DbSet<EnterPrise> EnterPrise { get; set; }
        public DbSet<Department> Department { get; set; }
        public DbSet<LoginAccountDepartment> LoginAccountDepartment { get; set; }
        public DbSet<LoginAccountEnterPrise> LoginAccountEnterPrise { get; set; }

        public DbSet<EnterPriseMeeting> EnterPriseMeeting { get; set; }
        public DbSet<DocumentSearchHistory> DocumentSearchHistory { get; set; }

        public DbSet<DocumentContentIndex> DocumentContentIndex { get; set; }
        public DbSet<CustomerSubscription> CustomerSubscriptions { get; set; }
        public DbSet<SubscriptionPlan> SubscriptionPlans { get; set; }
        public DbSet<SubscriptionPayment> SubscriptionPayments { get; set; }
        public DbSet<EnterpriseCreationRequest> EnterpriseCreationRequests { get; set; }
        public DbSet<DepartmentCreationRequest> DepartmentCreationRequests { get; set; }
        public DbSet<AccountActivation> AccountActivations { get; set; }
        public DbSet<SubscriptionEmailVerification> SubscriptionEmailVerifications { get; set; }
        public DbSet<DowntimeAnnouncement> DowntimeAnnouncements { get; set; }



        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<SubscriptionPlan>().ToTable("SubscriptionPlans").HasKey(x => x.Code);
            modelBuilder.ApplyConfiguration(new LoginAccountMapping());
            modelBuilder.ApplyConfiguration(new FileContentMapping());
            modelBuilder.ApplyConfiguration(new DocumentVersionMapping());
            modelBuilder.ApplyConfiguration(new FileContentNotesMapping());
            modelBuilder.ApplyConfiguration(new EnterPriseMapping());
            modelBuilder.ApplyConfiguration(new DepartmentMapping());
            modelBuilder.ApplyConfiguration(new LoginAccountDepartmentMapping());
            modelBuilder.ApplyConfiguration(new LoginAccountEnterPriseMapping());
            modelBuilder.ApplyConfiguration(new EnterPriseMeetingMapping());
            modelBuilder.ApplyConfiguration(new DocumentSearchHistoryMapping());
            modelBuilder.ApplyConfiguration(new DocumentContentIndexMapping());



        }

    }
}
