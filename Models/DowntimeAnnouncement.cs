using System;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class DowntimeAnnouncement
    {
        public long Id { get; set; }
        public string Message { get; set; }
        public string Subject { get; set; }
        public DateTimeOffset CreatedUtc { get; set; }
        public DateTimeOffset StartsUtc { get; set; }
        public DateTimeOffset EndsUtc { get; set; }
        public DateTimeOffset? ExpiresUtc { get; set; }
        public long CreatedByLoginAccountId { get; set; }
        public bool IsActive { get; set; }
    }
}
