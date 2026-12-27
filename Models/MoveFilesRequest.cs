using System.Collections.Generic;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class MoveFilesRequest
    {
        public List<long> FileContentIds { get; set; }
        public long TargetDepartmentId { get; set; }
    }
}
