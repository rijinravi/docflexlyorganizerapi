using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class DeleteFilesRequest
    {
        public List<long> FileContentIds { get; set; }
    }
}

