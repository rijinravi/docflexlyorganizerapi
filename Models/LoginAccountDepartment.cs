using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class LoginAccountDepartment
    {
        public long LoginAccountDepartmentID { get; set; }
        public long LoginAccountID { get; set; }
        public long DepartmentID { get; set; }
        public bool? IsActive { get; set; }
    }

    public class LoginAccountDepartmentDto
    {
        public long LoginAccountDepartmentID { get; set; }
        public long LoginAccountID { get; set; }
        public long DepartmentID { get; set; }
        public string DepartmentName { get; set; }
        public bool? IsActive { get; set; }
    }
}
