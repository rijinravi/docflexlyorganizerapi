using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class LoginAccountEnterPrise
    {
        public long LoginAccountEnterPriseID { get; set; }
        public long LoginAccountID { get; set; }
        public long EnterPriseID { get; set; }
        public bool? IsActive { get; set; }
    }

    public class LoginAccountEnterPriseDto
    {
        public long LoginAccountEnterPriseID { get; set; }
        public long LoginAccountID { get; set; }
        public long EnterPriseID { get; set; }
        public string EnterpriseName { get; set; }
        public bool? IsActive { get; set; }
        public long TotalStorageBytes { get; set; }
        public decimal TotalStorageMB { get; set; }
        public int DocumentCount { get; set; }
    }
}
