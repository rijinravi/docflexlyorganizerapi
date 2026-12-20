using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class FileSearchResponse
    {
        public int TotalRecords { get; set; }

        public int TotalDocumentPages { get; set; }

        public int PageNumber { get; set; }

        public int PageSize { get; set; }

        public int TotalPages { get; set; }

        public List<FileSearchItem> Files { get; set; }

          }

    public class FileSearchItem
    {
        public long FileContentID { get; set; }

        public string FileTitle { get; set; }

        public int? FilePageCount { get; set; }

        public decimal FileSizeKB { get; set; }

        public long? DepartmentId { get; set; }

        public string DepartmentName { get; set; }

        public DateTime Createddate { get; set; }

    }
}
