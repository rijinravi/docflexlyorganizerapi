using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class Department
    {
        public long DepartmenId { get; set; }
        public long EnterpriseId { get; set; }
        public string DepartmentName { get; set; }
        public string DepartmentColor { get; set; }
        public bool? Isactive { get; set; }
        public DateTimeOffset? CreatedDate { get; set; }

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public long TotalStorageBytes { get; set; }

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public decimal TotalStorageMB { get; set; }

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public int DocumentCount { get; set; }
    }
}
