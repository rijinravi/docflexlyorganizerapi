using System;

namespace EnterpriseContentOrganizerAPI.Models
{
    public class EnterPrise
    {
        public long EnterPriseID { get; set; }
        public string EnterpriseName { get; set; }
        public Guid? EnterpriseKey { get; set; }

        public string PrimaryAddressLine1 { get; set; }
        public string PrimaryAddressLine2 { get; set; }
        public string PrimaryCity { get; set; }
        public string PrimaryState { get; set; }
        public string PrimaryZip { get; set; }

        public string BillingAddressLine1 { get; set; }
        public string BillingAddressLine2 { get; set; }
        public string BillingCity { get; set; }
        public string BillingState { get; set; }
        public string BillingZip { get; set; }

        public string HomePhone { get; set; }
        public string CellPhone { get; set; }
        public string OfficePhone { get; set; }
        public string FaxNumber { get; set; }

        public string EmailAddress { get; set; }

        public long? IsActive { get; set; }

        public DateTimeOffset? CreatedDate { get; set; }
    }
}
