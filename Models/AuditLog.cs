using System;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class AuditLog
    {
        public long Id { get; set; }
        public long EnterpriseId { get; set; }
        public long? DepartmentId { get; set; }
        public long? DocumentId { get; set; }
        public long ActorLoginAccountId { get; set; }
        public string ActorName { get; set; }
        public string Action { get; set; }
        public string Category { get; set; }
        public string EntityType { get; set; }
        public string EntityName { get; set; }
        public string Details { get; set; }
        public DateTime OccurredUtc { get; set; }
    }
}
