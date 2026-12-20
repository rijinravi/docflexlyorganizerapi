using System;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class DepartmentAndEnterpriseViewModel
    {
        public long DepartmentId { get; set; }
        public string DepartmentName { get; set; }
        public string DepartmentColor { get; set; }
        public bool? IsActive { get; set; }
        public DateTimeOffset? CreatedDate { get; set; }

        public long EnterpriseId { get; set; }
        public string EnterpriseName { get; set; }
        public long TotalStorageBytes { get; set; }
        public decimal TotalStorageMB { get; set; }
        public int DocumentCount { get; set; }


    }
}
