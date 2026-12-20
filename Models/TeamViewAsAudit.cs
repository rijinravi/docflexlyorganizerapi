using System;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class TeamViewAsAudit
    {
        public long Id { get; set; }
        public long OwnerLoginAccountId { get; set; }
        public long MemberLoginAccountId { get; set; }
        public long EnterpriseId { get; set; }
        public DateTime StartedUtc { get; set; }
        public DateTime ExpiresUtc { get; set; }
        public string IpAddress { get; set; }
    }
}
