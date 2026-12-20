using System;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class DocumentSearchHistory
    {
        public long SearchHistoryID { get; set; }
        public long EnterpriseID { get; set; }
        public long? DepartmentID { get; set; }
        public long? UserID { get; set; }
        public string SearchTerm { get; set; }
        public string SearchType { get; set; }
        public int ResultCount { get; set; }
        public bool IsSuccessful { get; set; }
        public DateTime SearchDate { get; set; }
    }
}
