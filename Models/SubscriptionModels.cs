using System;
namespace EnterpriseContentOrganizerAPI.Models
{
    public class SubscriptionPlan
    {
        public string Code { get; set; }
        public string Name { get; set; }
        public int StorageGb { get; set; }
        public int StorageMb { get; set; }
        public long AmountPaise { get; set; }
        public string Currency { get; set; }
        public bool IsActive { get; set; }
        public bool IsDevelopmentOnly { get; set; }
        public int DisplayOrder { get; set; }
    }

    public class CustomerSubscription
    {
        public long Id { get; set; }
        public string Email { get; set; }
        public string PlanCode { get; set; }
        public int StorageGb { get; set; }
        public int StorageMb { get; set; }
        public long AmountPaise { get; set; }
        public long? EnterpriseId { get; set; }
        public string Currency { get; set; }
        public string Status { get; set; }
        public string RazorpayOrderId { get; set; }
        public string RazorpayPaymentId { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime? PaidUtc { get; set; }
        public DateTime? PeriodEndUtc { get; set; }
        // A lower plan is scheduled for the current period end; it does not alter
        // current access or storage until that date.
        public string PendingPlanCode { get; set; }
        public int? PendingStorageGb { get; set; }
        public int? PendingStorageMb { get; set; }
        public long? PendingAmountPaise { get; set; }
        public DateTime? PendingPlanEffectiveUtc { get; set; }
    }
    public class SubscriptionPayment
    {
        public long Id { get; set; }
        public long SubscriptionId { get; set; }
        public string RazorpayOrderId { get; set; }
        public string RazorpayPaymentId { get; set; }
        public long AmountPaise { get; set; }
        public string Status { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime? VerifiedUtc { get; set; }
    }
    public class EnterpriseCreationRequest
    {
        public long Id { get; set; }
        public long SubscriptionId { get; set; }
        public string Email { get; set; }
        public string EnterpriseName { get; set; }
        public string PrimaryAddressLine1 { get; set; }
        public string PrimaryCity { get; set; }
        public string PrimaryState { get; set; }
        public string PrimaryZip { get; set; }
        public string CellPhone { get; set; }
        public string Status { get; set; }
        public long? EnterpriseId { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime? ReviewedUtc { get; set; }
        public string ReviewNotes { get; set; }
    }
    public class DepartmentCreationRequest
    {
        public long Id { get; set; }
        public long EnterpriseId { get; set; }
        public long RequestedByLoginAccountId { get; set; }
        public string DepartmentName { get; set; }
        public string DepartmentColor { get; set; }
        public string Status { get; set; }
        public long? DepartmentId { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime? ReviewedUtc { get; set; }
        public string ReviewNotes { get; set; }
    }
    public class SubscriptionEmailVerification
    {
        public long Id { get; set; }
        public string Email { get; set; }
        public string CodeHash { get; set; }
        public DateTime ExpiresUtc { get; set; }
        public DateTime? VerifiedUtc { get; set; }
        public DateTime CreatedUtc { get; set; }
    }
    public class AccountActivation
    {
        public long Id { get; set; }
        public long LoginAccountId { get; set; }
        public string TokenHash { get; set; }
        public DateTime ExpiresUtc { get; set; }
        public DateTime? UsedUtc { get; set; }
        public DateTime CreatedUtc { get; set; }
    }
}

namespace EnterpriseContentOrganizerAPI.Models
{
    public class RenewalOrderRequest { public string PlanCode { get; set; } public long EnterpriseId { get; set; } }
    public class VerifyRenewalPaymentRequest { public long RenewalOrderId { get; set; } public string PaymentId { get; set; } public string Signature { get; set; } }
}

namespace EnterpriseContentOrganizerAPI.Models { public class EnterpriseSubscriptionRequest { public long EnterpriseId { get; set; } } }

namespace EnterpriseContentOrganizerAPI.Models
{
    public class TeamInviteRequest
    {
        public long EnterpriseId { get; set; }
        public string Name { get; set; }
        public string Email { get; set; }
        public string MobileNumber { get; set; }
        public long[] DepartmentIds { get; set; }
    }

    public class TeamDepartmentUpdateRequest
    {
        public long EnterpriseId { get; set; }
        public long[] DepartmentIds { get; set; }
    }
}
