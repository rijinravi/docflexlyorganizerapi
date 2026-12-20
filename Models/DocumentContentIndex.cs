using System;

namespace EnterpriseContentOrganizerAPI.Models
{
    /// <summary>
    /// Searchable text extracted from one PDF page or one Excel worksheet.
    /// The original binary remains in FileContent until storage migration is performed.
    /// </summary>
    public class DocumentContentIndex
    {
        public long DocumentContentIndexID { get; set; }
        public long FileContentID { get; set; }
        public long? DepartmentId { get; set; }
        public string ContentType { get; set; }
        public string Location { get; set; }
        public string ExtractedText { get; set; }
        public DateTime IndexedDate { get; set; }
    }
}
