using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class FileContentNotes
    {
        public long FileContentNotesID { get; set; }

        public long FileContentID { get; set; }

        public string FileNotes { get; set; }

        public string CreatedBy { get; set; }

        public long? CreatedByLoginAccountID { get; set; }

        public bool IsDeleted { get; set; }

        public long? DeletedByLoginAccountID { get; set; }

        public DateTimeOffset? DeletedDate { get; set; }

        public DateTimeOffset CreateDate { get; set; }
    }
}
