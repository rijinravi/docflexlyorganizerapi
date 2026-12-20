using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class FileSearchRequest
    {
        public List<long> DepartmentIds { get; set; } = new List<long>();

        public string FileTitle { get; set; }

        // Searches saved FileContentNotes.FileNotes metadata.
        public string FileNotes { get; set; }

        public string FileContent { get; set; }

        public DateTime? FromDate { get; set; }

        public DateTime? ToDate { get; set; }

        public int PageNumber { get; set; } = 1;

        public int PageSize { get; set; } = 20;
    }
}
