using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.ComponentModel.DataAnnotations.Schema;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class LoginAccount
    {

        public long LoginAccountID { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
        [NotMapped]
        public string ConfirmPassword { get; set; }
        public string EmailAddress { get; set; }
        public string DisplayName { get; set; }
        public string MobileNumber { get; set; }
        public Boolean? IsActive { get; set; }
        public Boolean? IsSpecialUser { get; set; }
        public Boolean? IsSuperAdmin { get; set; }
        public DateTimeOffset CreatedDate { get; set; }


    }

}
