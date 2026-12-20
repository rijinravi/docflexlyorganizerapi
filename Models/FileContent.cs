using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.ComponentModel.DataAnnotations.Schema;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class FileContent
    {
        public long FileContentID { get; set; }

        public string FileTitle { get; set; }
   
        public byte[] FileContentData { get; set; }

        public string FilePath { get; set; }

        // Azure Blob object key. Null means this is a legacy SQL-binary document.
        public string StorageKey { get; set; }

        public int? FilePageCount { get; set; }

        public int? FileStatus { get; set; }

        public long? IsDeleted { get; set; }

        public string FileSize { get; set; }

        public long? Createdby { get; set; }

        public DateTime CreatedDate { get; set; }

        public long? DepartmentId { get; set; }

        // Returned to the Angular upload UI; not persisted in FileContent.
        [NotMapped]
        public bool? ContentIndexingSucceeded { get; set; }

        [NotMapped]
        public string ContentIndexingMessage { get; set; }
    }
}
