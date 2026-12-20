using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class EnterPriseMeeting
    {
        public long Id { get; set; }

        public long EnterPriseId { get; set; }

        public string Title { get; set; }

        public string Description { get; set; }

        public string VideoUrl { get; set; }

        public bool IsAvailable { get; set; }

        public DateTime? MeetingDate { get; set; }

        public DateTime CreatedDate { get; set; }
    }
}
