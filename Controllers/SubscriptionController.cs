using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using EnterpriseContentOrganizerAPI.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using System;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using MailKit.Security;
using MimeKit;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using System.IdentityModel.Tokens.Jwt;

namespace EnterpriseContentOrganizerAPI.Controllers
{
    [Route("api/subscriptions")]
    [ApiController]
    public class SubscriptionController : ControllerBase
    {
        private readonly DataDbContext _db;
        private readonly IConfiguration _config;
        private readonly IHttpClientFactory _clients;
        private readonly IPasswordHasher<LoginAccount> _hasher;
        private readonly ILogger<SubscriptionController> _logger;
        private readonly IWebHostEnvironment _environment;

        public SubscriptionController(DataDbContext db, IConfiguration config, IHttpClientFactory clients,
            IPasswordHasher<LoginAccount> hasher, ILogger<SubscriptionController> logger, IWebHostEnvironment environment)
        { _db = db; _config = config; _clients = clients; _hasher = hasher; _logger = logger; _environment = environment; }

        private async Task<PlanDefinition[]> Plans()
        {
            var query = _db.SubscriptionPlans.AsNoTracking().Where(x => x.IsActive);
            if (!_environment.IsDevelopment())
                query = query.Where(x => !x.IsDevelopmentOnly);

            return await query.OrderBy(x => x.DisplayOrder).ThenBy(x => x.Name)
                .Select(x => new PlanDefinition
                {
                    code = x.Code,
                    name = x.Name,
                    storageGb = x.StorageGb,
                    storageMb = x.StorageMb,
                    amountPaise = x.AmountPaise,
                    currency = x.Currency
                }).ToArrayAsync();
        }

        [AllowAnonymous, HttpGet("plans")]
        public async Task<IActionResult> GetPlans() => Ok(await Plans());

        [AllowAnonymous, HttpPost("check-email")]
        public async Task<IActionResult> CheckEmail([FromBody] EmailRequest request)
        {
            if (request == null || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(request.Email))
                return BadRequest(new { message = "Enter a valid email address." });
            var email = request.Email.Trim().ToLowerInvariant();
            var accountExists = await _db.loginAccount.AnyAsync(x => x.EmailAddress.ToLower() == email || x.Username.ToLower() == email);
            var openSubscription = await _db.CustomerSubscriptions.AnyAsync(x => x.Email.ToLower() == email &&
                (x.Status == "PendingPayment" || x.Status == "Paid" || x.Status == "EnterprisePending" || x.Status == "Active"));
            return Ok(new
            {
                available = !accountExists && !openSubscription,
                message = accountExists ? "This email is already registered. Please sign in." :
                    openSubscription ? "A subscription or onboarding request already exists for this email." : "Email is available."
            });
        }

        [AllowAnonymous, HttpPost("send-email-otp")]
        public async Task<IActionResult> SendEmailOtp([FromBody] EmailRequest request)
        {
            if (request == null || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(request.Email)) return BadRequest(new { message = "Enter a valid email address." });
            var email = request.Email.Trim().ToLowerInvariant();
            if (await _db.loginAccount.AnyAsync(x => x.EmailAddress.ToLower() == email || x.Username.ToLower() == email)) return Conflict(new { message = "This email is already registered. Please sign in." });
            var code = RandomNumberGenerator.GetInt32(100000, 999999).ToString();
            _db.SubscriptionEmailVerifications.Add(new SubscriptionEmailVerification { Email = email, CodeHash = Sha256(code), ExpiresUtc = DateTime.UtcNow.AddMinutes(10), CreatedUtc = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            var sent = await SendOtpEmail(email, code);
            if (!sent) return StatusCode(503, new { message = "Unable to send verification email. Please contact support." });
            return Ok(new { message = "A verification code has been sent to your email address." });
        }
        [AllowAnonymous, HttpPost("verify-email-otp")]
        public async Task<IActionResult> VerifyEmailOtp([FromBody] VerifyEmailOtpRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Code)) return BadRequest();
            var email = request.Email.Trim().ToLowerInvariant(); var hash = Sha256(request.Code.Trim());
            var row = await _db.SubscriptionEmailVerifications.Where(x => x.Email == email && x.CodeHash == hash && x.VerifiedUtc == null && x.ExpiresUtc > DateTime.UtcNow).OrderByDescending(x => x.CreatedUtc).FirstOrDefaultAsync();
            if (row == null) return BadRequest(new { message = "The verification code is invalid or expired." });
            row.VerifiedUtc = DateTime.UtcNow; await _db.SaveChangesAsync(); return Ok(new { verified = true, message = "Email address verified." });
        }

        [AllowAnonymous, HttpPost("create-order")]
        public async Task<IActionResult> CreateOrder([FromBody] CreateOrderRequest request)
        {
            if (request == null || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(request.Email))
                return BadRequest(new { message = "A valid email address is required." });
            var email = request.Email.Trim().ToLowerInvariant();
            var emailVerified = await _db.SubscriptionEmailVerifications.AnyAsync(x => x.Email == email && x.VerifiedUtc != null && x.VerifiedUtc > DateTime.UtcNow.AddMinutes(-30));
            if (!emailVerified) return BadRequest(new { message = "Verify your email address before starting payment." });
            var exists = await _db.loginAccount.AnyAsync(x => x.EmailAddress.ToLower() == email || x.Username.ToLower() == email);
            if (exists) return Conflict(new { message = "This email is already registered." });
            var plan = (await Plans()).FirstOrDefault(x => x.code == request.PlanCode);
            if (plan == null) return BadRequest(new { message = "Select a valid subscription plan." });
            var keyId = _config["Razorpay:KeyId"];
            var keySecret = _config["Razorpay:KeySecret"];
            if (string.IsNullOrWhiteSpace(keyId) || string.IsNullOrWhiteSpace(keySecret) || keyId.Contains("YOUR_"))
                return StatusCode(503, new { message = "Online payments are not configured yet. Please contact DocFlexly." });

            var sub = new CustomerSubscription
            {
                Email = email,
                PlanCode = (string)plan.code,
                StorageGb = (int)plan.storageGb,
                StorageMb = (int)plan.storageMb,
                AmountPaise = (long)plan.amountPaise,
                Currency = "INR",
                Status = "PendingPayment",
                CreatedUtc = DateTime.UtcNow
            };
            _db.CustomerSubscriptions.Add(sub); await _db.SaveChangesAsync();
            try
            {
                var client = _clients.CreateClient();
                var auth = Convert.ToBase64String(Encoding.UTF8.GetBytes(keyId + ":" + keySecret));
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", auth);
                var payload = new { amount = sub.AmountPaise, currency = "INR", receipt = "DFSUB" + sub.Id, notes = new { subscriptionId = sub.Id, email = sub.Email, planCode = sub.PlanCode } };
                var response = await client.PostAsync("https://api.razorpay.com/v1/orders",
                    new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"));
                var body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode) { sub.Status = "PaymentOrderFailed"; await _db.SaveChangesAsync(); _logger.LogError("Razorpay order creation failed: {Body}", body); return StatusCode(502, new { message = "Unable to create payment order. Please try again." }); }
                using (var doc = JsonDocument.Parse(body)) sub.RazorpayOrderId = doc.RootElement.GetProperty("id").GetString();
                await _db.SaveChangesAsync();
                return Ok(new { subscriptionId = sub.Id, orderId = sub.RazorpayOrderId, amount = sub.AmountPaise, currency = "INR", keyId });
            }
            catch (Exception ex) { sub.Status = "PaymentOrderFailed"; await _db.SaveChangesAsync(); _logger.LogError(ex, "Razorpay order creation failed"); return StatusCode(502, new { message = "Unable to create payment order." }); }
        }

        // Resume a paid subscription after a browser refresh. A fresh, verified email OTP is required.
        [AllowAnonymous, HttpPost("resume-paid-subscription")]
        public async Task<IActionResult> ResumePaidSubscription([FromBody] ResumePaidSubscriptionRequest request)
        {
            if (request == null ||
                !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(request.Email))
                return BadRequest(new { message = "A valid email address is required." });

            var email = request.Email.Trim().ToLowerInvariant();
            var otpVerified = await _db.SubscriptionEmailVerifications.AnyAsync(x =>
                x.Email == email && x.VerifiedUtc != null &&
                x.VerifiedUtc > DateTime.UtcNow.AddMinutes(-10));
            if (!otpVerified) return Unauthorized(new { message = "Verify your email address again to recover this payment." });

            var sub = await _db.CustomerSubscriptions
                .Where(x => x.Email.ToLower() == email &&
                    (x.Status == "Paid" || x.Status == "EnterprisePending" || x.Status == "Active"))
                .OrderByDescending(x => x.CreatedUtc)
                .FirstOrDefaultAsync();
            if (sub == null) return NotFound(new { message = "The subscription was not found for this email." });

            var enterpriseRequest = await _db.EnterpriseCreationRequests
                .Where(x => x.SubscriptionId == sub.Id)
                .Select(x => new { x.Id, x.Status })
                .FirstOrDefaultAsync();

            if (sub.Status == "Paid")
                return Ok(new { success = true, subscriptionId = sub.Id, status = sub.Status, requestSubmitted = false, message = "Payment recovered. Submit your enterprise details." });

            if (sub.Status == "EnterprisePending" || sub.Status == "Active")
                return Ok(new { success = true, subscriptionId = sub.Id, status = sub.Status, requestSubmitted = true, requestStatus = enterpriseRequest == null ? sub.Status : enterpriseRequest.Status, message = "An enterprise request has already been submitted for this subscription." });

            return Conflict(new { message = "This subscription does not have a verified payment." });
        }

        [AllowAnonymous, HttpPost("verify-payment")]
        public async Task<IActionResult> VerifyPayment([FromBody] VerifyPaymentRequest request)
        {
            if (request == null || request.SubscriptionId <= 0 || string.IsNullOrWhiteSpace(request.PaymentId) || string.IsNullOrWhiteSpace(request.Signature)) return BadRequest();
            var sub = await _db.CustomerSubscriptions.FirstOrDefaultAsync(x => x.Id == request.SubscriptionId);
            if (sub == null || string.IsNullOrWhiteSpace(sub.RazorpayOrderId)) return NotFound();
            if (sub.Status == "Paid" || sub.Status == "EnterprisePending" || sub.Status == "Active") return Ok(new { success = true, message = "Payment already verified." });
            var secret = _config["Razorpay:KeySecret"];
            var expected = HmacHex(secret, sub.RazorpayOrderId + "|" + request.PaymentId);
            if (!FixedEquals(expected, request.Signature)) return BadRequest(new { message = "Payment signature validation failed." });
            // Confirm the payment against Razorpay, not only the browser callback.
            var keyId = _config["Razorpay:KeyId"];
            var client = _clients.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(keyId + ":" + secret)));
            var paymentResponse = await client.GetAsync("https://api.razorpay.com/v1/payments/" + Uri.EscapeDataString(request.PaymentId));
            if (!paymentResponse.IsSuccessStatusCode) return StatusCode(502, new { message = "Unable to confirm payment status with Razorpay." });
            using (var doc = JsonDocument.Parse(await paymentResponse.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                var orderId = root.GetProperty("order_id").GetString();
                var amount = root.GetProperty("amount").GetInt64();
                var status = root.GetProperty("status").GetString();
                if (orderId != sub.RazorpayOrderId || amount != sub.AmountPaise || (status != "captured" && status != "authorized"))
                    return BadRequest(new { message = "Payment is not captured or does not match this order." });
                if (status != "captured") return Conflict(new { message = "Payment is authorised but not captured yet. Please retry status verification shortly." });
            }
            sub.RazorpayPaymentId = request.PaymentId; sub.Status = "Paid"; sub.PaidUtc = DateTime.UtcNow; sub.PeriodEndUtc = DateTime.UtcNow.AddDays(30);
            _db.SubscriptionPayments.Add(new SubscriptionPayment { SubscriptionId = sub.Id, RazorpayOrderId = sub.RazorpayOrderId, RazorpayPaymentId = request.PaymentId, AmountPaise = sub.AmountPaise, Status = "Captured", CreatedUtc = DateTime.UtcNow, VerifiedUtc = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return Ok(new { success = true, subscriptionId = sub.Id, message = "Payment verified. You can now request enterprise creation." });
        }

        [AllowAnonymous, HttpPost("razorpay-webhook")]
        public async Task<IActionResult> RazorpayWebhook()
        {
            var webhookSecret = _config["Razorpay:WebhookSecret"];
            if (string.IsNullOrWhiteSpace(webhookSecret)) return StatusCode(503);
            string rawBody; using (var reader = new StreamReader(Request.Body, Encoding.UTF8)) rawBody = await reader.ReadToEndAsync();
            var signature = Request.Headers["X-Razorpay-Signature"].FirstOrDefault();
            if (!FixedEquals(HmacHex(webhookSecret, rawBody), signature)) return Unauthorized();
            try
            {
                using (var doc = JsonDocument.Parse(rawBody))
                {
                    var root = doc.RootElement; var eventName = root.TryGetProperty("event", out var ev) ? ev.GetString() : null;
                    if (eventName == "payment.captured" || eventName == "order.paid")
                    {
                        var payment = root.GetProperty("payload").GetProperty("payment").GetProperty("entity");
                        var paymentId = payment.GetProperty("id").GetString(); var orderId = payment.GetProperty("order_id").GetString(); var amount = payment.GetProperty("amount").GetInt64();
                        var sub = await _db.CustomerSubscriptions.FirstOrDefaultAsync(x => x.RazorpayOrderId == orderId);
                        var paymentAlreadyRecorded = await _db.SubscriptionPayments.AnyAsync(x => x.RazorpayPaymentId == paymentId);
                        if (sub != null && sub.AmountPaise == amount && !paymentAlreadyRecorded)
                        {
                            var now = DateTime.UtcNow;
                            if (sub.Status == "RenewalPending")
                            {
                                var current = await _db.CustomerSubscriptions.Where(x => x.EnterpriseId == sub.EnterpriseId &&
                                    (x.Status == "Active" || x.Status == "Expired" || x.Status == "GracePeriod"))
                                    .OrderByDescending(x => x.PeriodEndUtc).FirstOrDefaultAsync();
                                if (current != null)
                                {
                                    var baseDate = current.PeriodEndUtc.HasValue && current.PeriodEndUtc.Value > now ? current.PeriodEndUtc.Value : now;
                                    current.PlanCode = sub.PlanCode; current.StorageGb = sub.StorageGb; current.StorageMb = sub.StorageMb; current.AmountPaise = sub.AmountPaise;
                                    current.PendingPlanCode = null; current.PendingStorageGb = null; current.PendingStorageMb = null;
                                    current.PendingAmountPaise = null; current.PendingPlanEffectiveUtc = null;
                                    current.Status = "Active"; current.PaidUtc = now; current.PeriodEndUtc = baseDate.AddDays(30);
                                    sub.Status = "RenewalPaid"; sub.RazorpayPaymentId = paymentId; sub.PaidUtc = now; sub.PeriodEndUtc = current.PeriodEndUtc;
                                }
                            }
                            else
                            {
                                sub.RazorpayPaymentId = paymentId; sub.Status = "Paid"; sub.PaidUtc = now; sub.PeriodEndUtc = now.AddDays(30);
                            }
                            _db.SubscriptionPayments.Add(new SubscriptionPayment { SubscriptionId = sub.Id, RazorpayOrderId = orderId, RazorpayPaymentId = paymentId, AmountPaise = amount, Status = "Captured", CreatedUtc = now, VerifiedUtc = now });
                            await _db.SaveChangesAsync();
                        }
                    }
                }
                return Ok();
            }
            catch (Exception ex) { _logger.LogError(ex, "Razorpay webhook processing failed"); return BadRequest(); }
        }

        [AllowAnonymous, HttpPost("enterprise-request")]
        public async Task<IActionResult> RequestEnterprise([FromBody] EnterpriseRequestInput request)
        {
            if (request == null || request.SubscriptionId <= 0 || string.IsNullOrWhiteSpace(request.EnterpriseName)) return BadRequest(new { message = "Enterprise name is required." });
            var sub = await _db.CustomerSubscriptions.FirstOrDefaultAsync(x => x.Id == request.SubscriptionId && x.Status == "Paid");
            if (sub == null) return BadRequest(new { message = "A verified payment is required before enterprise creation." });
            if (await _db.EnterpriseCreationRequests.AnyAsync(x => x.SubscriptionId == sub.Id)) return Conflict(new { message = "An enterprise request already exists." });
            var requestedEmail = (sub.Email ?? string.Empty).Trim().ToLowerInvariant();
            var normalizedEnterpriseName = request.EnterpriseName.Trim().ToLowerInvariant();
            var duplicateEnterpriseName = await _db.EnterPrise.AnyAsync(x =>
                x.EmailAddress != null &&
                x.EmailAddress.Trim().ToLower() == requestedEmail &&
                x.EnterpriseName.Trim().ToLower() == normalizedEnterpriseName);
            if (duplicateEnterpriseName)
                return Conflict(new { code = "DUPLICATE_ENTERPRISE_NAME", message = "An enterprise with this name already exists for this customer." });

            var duplicatePendingName = await _db.EnterpriseCreationRequests.AnyAsync(x =>
                (x.Status == "Pending" || x.Status == "Approved") &&
                x.Email != null && x.Email.Trim().ToLower() == requestedEmail &&
                x.EnterpriseName.Trim().ToLower() == normalizedEnterpriseName);
            if (duplicatePendingName)
                return Conflict(new { code = "DUPLICATE_ENTERPRISE_NAME", message = "An enterprise request with this name already exists for this customer." });

            if (await _db.loginAccount.AnyAsync(x =>
                (x.EmailAddress != null && x.EmailAddress.ToLower() == requestedEmail) ||
                (x.Username != null && x.Username.ToLower() == requestedEmail)))
                return Conflict(new { code = "EMAIL_ALREADY_REGISTERED", message = "This email address is already registered with DocFlexly and cannot be used to create another enterprise account." });
            if (!IsValidIndianMobile(request.Phone))
                return BadRequest(new { code = "INVALID_MOBILE_NUMBER", message = "Enter a valid 10-digit Indian mobile number starting with 6, 7, 8 or 9." });
            if (!string.IsNullOrWhiteSpace(request.Zip) && !IsValidIndianPinCode(request.Zip))
                return BadRequest(new { code = "INVALID_PIN_CODE", message = "Enter a valid 6-digit Indian PIN code." });
            var requestedPhone = NormalizePhone(request.Phone);
            if (await _db.EnterPrise.AnyAsync(x => x.EmailAddress != null &&
                x.EmailAddress.Trim().ToLower() == requestedEmail))
                return Conflict(new { code = "EMAIL_ALREADY_REGISTERED", message = "This email address is already associated with an existing DocFlexly enterprise." });
            if (requestedPhone != "0" && await _db.EnterPrise.AnyAsync(x =>
                x.CellPhone != null && x.CellPhone.Replace("+", "").Replace("-", "").Replace("(", "").Replace(")", "").Replace(" ", "").Replace(".", "") == requestedPhone))
                return Conflict(new { code = "MOBILE_ALREADY_REGISTERED", message = "This mobile number is already associated with an existing DocFlexly enterprise." });
            // LoginAccount.MobileNumber is stored as BIGINT through an EF value converter.
            // Compare the validated digits-only value directly; SQL string Replace calls on
            // this converted property cause EF to convert punctuation constants to Int64.
            if (requestedPhone != "0" && await _db.loginAccount.AnyAsync(x =>
                x.MobileNumber != null && x.MobileNumber == requestedPhone))
                return Conflict(new { code = "MOBILE_ALREADY_REGISTERED", message = "This mobile number is already registered with DocFlexly and cannot be used for another enterprise account." });
            var duplicateRequest = await _db.EnterpriseCreationRequests.AnyAsync(x =>
                (x.Status == "Pending" || x.Status == "Approved") &&
                ((x.Email != null && x.Email.Trim().ToLower() == requestedEmail) ||
                 (requestedPhone != "0" && x.CellPhone != null && x.CellPhone.Replace("+", "").Replace("-", "").Replace("(", "").Replace(")", "").Replace(" ", "").Replace(".", "") == requestedPhone)));
            if (duplicateRequest)
                return Conflict(new { message = "An enterprise request already exists with this email address or mobile number." });
            _db.EnterpriseCreationRequests.Add(new EnterpriseCreationRequest { SubscriptionId = sub.Id, Email = requestedEmail, EnterpriseName = request.EnterpriseName.Trim(), PrimaryAddressLine1 = request.AddressLine1, PrimaryCity = request.City, PrimaryState = request.State, PrimaryZip = request.Zip, CellPhone = request.Phone, Status = "Pending", CreatedUtc = DateTime.UtcNow });
            sub.Status = "EnterprisePending"; await _db.SaveChangesAsync();
            return Ok(new { message = "Enterprise request submitted for administrator approval." });
        }

        [Authorize, HttpPost("department-request")]
        public IActionResult RequestDepartment([FromBody] DepartmentRequestInput request)
        {
            // Department requests are retired. Customers now create departments directly
            // through CustomerDepartmentManagement after server-side ownership checks.
            return StatusCode(410, new { message = "Department approval is no longer required. Create the department from Department Settings." });
        }

        [Authorize, HttpGet("my-subscription")]
        public async Task<IActionResult> MySubscription([FromQuery] long enterpriseId)
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity.Name;
            var account = await _db.loginAccount.FirstOrDefaultAsync(x => x.Username == username && x.IsActive == true);
            if (account == null) return Unauthorized();
            var enterpriseIds = await _db.LoginAccountEnterPrise
                .Where(x => x.LoginAccountID == account.LoginAccountID && x.IsActive == true)
                .Select(x => x.EnterPriseID).ToListAsync();
            if (!enterpriseIds.Any()) return NotFound(new { message = "No enterprise is linked to this account." });
            if (enterpriseId <= 0 || !enterpriseIds.Contains(enterpriseId)) return Forbid();
            var sub = await _db.CustomerSubscriptions
                .Where(x => x.EnterpriseId == enterpriseId &&
                    (x.Status == "Active" || x.Status == "Expired" || x.Status == "GracePeriod"))
                .OrderByDescending(x => x.PeriodEndUtc).FirstOrDefaultAsync();
            if (sub == null) return NotFound(new { message = "No subscription was found for this enterprise." });

            // Every active enterprise member may VIEW the shared subscription summary.
            // Only the account whose email owns the subscription may manage billing or
            // see payment history. Do not use the owner-email check to block team members
            // from reading the shared plan, storage allowance, or expiry date.
            var isPrimarySubscriber = string.Equals(
                sub.Email, account.EmailAddress, StringComparison.OrdinalIgnoreCase);

            // Apply scheduled plan changes only when the primary subscriber reads the
            // subscription; a team member's read request must not mutate billing state.
            if (isPrimarySubscriber)
            {
                ApplyScheduledDowngradeIfDue(sub);
                await _db.SaveChangesAsync();
            }

            var enterpriseName = await _db.EnterPrise.Where(x => x.EnterPriseID == sub.EnterpriseId.Value)
                .Select(x => x.EnterpriseName).FirstOrDefaultAsync();

            // Payment history contains billing-related information and remains owner-only.
            // Return an empty collection for members to preserve the existing response shape.
            object payments;
            if (isPrimarySubscriber)
            {
                payments = await _db.SubscriptionPayments
                    .Where(x => x.SubscriptionId == sub.Id || _db.CustomerSubscriptions
                        .Any(s => s.Id == x.SubscriptionId && s.EnterpriseId == enterpriseId))
                    .OrderByDescending(x => x.CreatedUtc).Take(20)
                    .Select(x => new { x.Id, x.AmountPaise, x.Status, x.CreatedUtc, x.VerifiedUtc, x.RazorpayPaymentId })
                    .ToListAsync();
            }
            else
            {
                payments = new object[0];
            }

            return Ok(new
            {
                subscriptionId = sub.Id,
                enterpriseId = sub.EnterpriseId,
                enterpriseName,
                // Keep the subscription owner's email for owner compatibility; team members
                // receive their own email rather than the billing contact's address.
                email = isPrimarySubscriber ? sub.Email : account.EmailAddress,
                planCode = sub.PlanCode,
                storageGb = sub.StorageGb,
                storageMb = sub.StorageMb,
                amountPaise = sub.AmountPaise,
                currency = sub.Currency,
                status = sub.Status,
                periodEndUtc = sub.PeriodEndUtc,
                pendingPlanCode = sub.PendingPlanCode,
                pendingStorageGb = sub.PendingStorageGb,
                pendingStorageMb = sub.PendingStorageMb,
                pendingAmountPaise = sub.PendingAmountPaise,
                pendingPlanEffectiveUtc = sub.PendingPlanEffectiveUtc,
                isPrimarySubscriber,
                canManageSubscription = isPrimarySubscriber,
                payments
            });
        }

        [Authorize, HttpPost("create-renewal-order")]
        public async Task<IActionResult> CreateRenewalOrder([FromBody] RenewalOrderRequest request)
        {
            if (request == null) return BadRequest(new { message = "Select a plan." });
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity.Name;
            var account = await _db.loginAccount.FirstOrDefaultAsync(x => x.Username == username && x.IsActive == true);
            if (account == null) return Unauthorized();
            var enterpriseIds = await _db.LoginAccountEnterPrise
                .Where(x => x.LoginAccountID == account.LoginAccountID && x.IsActive == true)
                .Select(x => x.EnterPriseID).ToListAsync();
            if (request.EnterpriseId <= 0 || !enterpriseIds.Contains(request.EnterpriseId)) return Forbid();
            var current = await _db.CustomerSubscriptions
                .Where(x => x.EnterpriseId == request.EnterpriseId &&
                    (x.Status == "Active" || x.Status == "Expired" || x.Status == "GracePeriod"))
                .OrderByDescending(x => x.PeriodEndUtc).FirstOrDefaultAsync();
            if (current == null) return NotFound(new { message = "No renewable subscription was found." });
            if (!string.Equals(current.Email, account.EmailAddress, StringComparison.OrdinalIgnoreCase))
                return Forbid();
            ApplyScheduledDowngradeIfDue(current);
            var plan = (await Plans()).FirstOrDefault(x => x.code == request.PlanCode);
            if (plan == null) return BadRequest(new { message = "Select a valid plan." });

            // Downgrades are scheduled for the end of the already-paid period.
            // No payment is collected and current benefits remain unchanged.
            if (plan.storageGb < current.StorageGb)
            {
                if (!current.PeriodEndUtc.HasValue || current.PeriodEndUtc.Value <= DateTime.UtcNow)
                    return Conflict(new { message = "The current subscription period has ended. Please renew the plan instead." });
                current.PendingPlanCode = plan.code;
                current.PendingStorageGb = plan.storageGb;
                current.PendingStorageMb = plan.storageMb;
                current.PendingAmountPaise = plan.amountPaise;
                current.PendingPlanEffectiveUtc = current.PeriodEndUtc.Value;
                await _db.SaveChangesAsync();
                return Ok(new
                {
                    scheduled = true,
                    planCode = plan.code,
                    effectiveUtc = current.PendingPlanEffectiveUtc,
                    message = "Downgrade scheduled. Your current plan remains active until the renewal date."
                });
            }
            var keyId = _config["Razorpay:KeyId"]; var secret = _config["Razorpay:KeySecret"];
            if (string.IsNullOrWhiteSpace(keyId) || string.IsNullOrWhiteSpace(secret))
                return StatusCode(503, new { message = "Online payments are not configured." });
            var orderRow = new CustomerSubscription
            {
                Email = current.Email,
                PlanCode = plan.code,
                StorageGb = plan.storageGb,
                StorageMb = plan.storageMb,
                AmountPaise = plan.amountPaise,
                Currency = "INR",
                EnterpriseId = current.EnterpriseId,
                Status = "RenewalPending",
                CreatedUtc = DateTime.UtcNow
            };
            _db.CustomerSubscriptions.Add(orderRow); await _db.SaveChangesAsync();
            try
            {
                var client = _clients.CreateClient();
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(keyId + ":" + secret)));
                var payload = new
                {
                    amount = orderRow.AmountPaise,
                    currency = "INR",
                    receipt = "DFREN" + orderRow.Id,
                    notes = new { subscriptionId = current.Id, renewalOrderId = orderRow.Id, enterpriseId = current.EnterpriseId, planCode = plan.code }
                };
                var response = await client.PostAsync("https://api.razorpay.com/v1/orders",
                    new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"));
                var body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode) { orderRow.Status = "PaymentOrderFailed"; await _db.SaveChangesAsync(); return StatusCode(502, new { message = "Unable to create renewal order." }); }
                using (var doc = JsonDocument.Parse(body)) orderRow.RazorpayOrderId = doc.RootElement.GetProperty("id").GetString();
                await _db.SaveChangesAsync();
                return Ok(new
                {
                    renewalOrderId = orderRow.Id,
                    subscriptionId = current.Id,
                    orderId = orderRow.RazorpayOrderId,
                    amount = orderRow.AmountPaise,
                    currency = "INR",
                    keyId,
                    planCode = plan.code
                });
            }
            catch (Exception ex) { orderRow.Status = "PaymentOrderFailed"; await _db.SaveChangesAsync(); _logger.LogError(ex, "Renewal order creation failed"); return StatusCode(502, new { message = "Unable to create renewal order." }); }
        }

        [Authorize, HttpPost("cancel-scheduled-downgrade")]
        public async Task<IActionResult> CancelScheduledDowngrade([FromBody] EnterpriseSubscriptionRequest request)
        {
            if (request == null || request.EnterpriseId <= 0) return BadRequest();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity.Name;
            var account = await _db.loginAccount.FirstOrDefaultAsync(x => x.Username == username && x.IsActive == true);
            if (account == null) return Unauthorized();
            var isMember = await _db.LoginAccountEnterPrise.AnyAsync(x =>
                x.LoginAccountID == account.LoginAccountID && x.EnterPriseID == request.EnterpriseId && x.IsActive == true);
            if (!isMember) return Forbid();
            var current = await _db.CustomerSubscriptions
                .Where(x => x.EnterpriseId == request.EnterpriseId &&
                    (x.Status == "Active" || x.Status == "Expired" || x.Status == "GracePeriod"))
                .OrderByDescending(x => x.PeriodEndUtc).FirstOrDefaultAsync();
            if (current == null) return NotFound(new { message = "Subscription not found." });
            if (!string.Equals(current.Email, account.EmailAddress, StringComparison.OrdinalIgnoreCase))
                return Forbid();
            ApplyScheduledDowngradeIfDue(current);
            if (string.IsNullOrWhiteSpace(current.PendingPlanCode))
                return Conflict(new { message = "There is no pending downgrade to cancel." });
            current.PendingPlanCode = null;
            current.PendingStorageGb = null; current.PendingStorageMb = null;
            current.PendingAmountPaise = null;
            current.PendingPlanEffectiveUtc = null;
            await _db.SaveChangesAsync();
            return Ok(new { success = true, message = "Scheduled downgrade cancelled. Your current plan will continue." });
        }

        private static void ApplyScheduledDowngradeIfDue(CustomerSubscription subscription)
        {
            if (subscription == null || string.IsNullOrWhiteSpace(subscription.PendingPlanCode) ||
                !subscription.PendingPlanEffectiveUtc.HasValue ||
                DateTime.UtcNow < subscription.PendingPlanEffectiveUtc.Value)
                return;

            subscription.PlanCode = subscription.PendingPlanCode;
            subscription.StorageGb = subscription.PendingStorageGb ?? subscription.StorageGb;
            subscription.StorageMb = subscription.PendingStorageMb ?? subscription.StorageMb;
            subscription.AmountPaise = subscription.PendingAmountPaise ?? subscription.AmountPaise;
            subscription.PendingPlanCode = null;
            subscription.PendingStorageGb = null;
            subscription.PendingStorageMb = null;
            subscription.PendingAmountPaise = null;
            subscription.PendingPlanEffectiveUtc = null;
        }

        [Authorize, HttpPost("verify-renewal-payment")]
        public async Task<IActionResult> VerifyRenewalPayment([FromBody] VerifyRenewalPaymentRequest request)
        {
            if (request == null || request.RenewalOrderId <= 0 || string.IsNullOrWhiteSpace(request.PaymentId) || string.IsNullOrWhiteSpace(request.Signature)) return BadRequest();
            var orderRow = await _db.CustomerSubscriptions.FirstOrDefaultAsync(x => x.Id == request.RenewalOrderId);
            if (orderRow != null && orderRow.Status == "RenewalPaid")
                return Ok(new { success = true, message = "Renewal payment already verified.", periodEndUtc = orderRow.PeriodEndUtc });
            if (orderRow == null || orderRow.Status != "RenewalPending")
                return Conflict(new { message = "This renewal order is already processed or unavailable." });

            // Renewal verification changes the shared subscription and is owner-only.
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity.Name;
            var account = await _db.loginAccount.FirstOrDefaultAsync(x => x.Username == username && x.IsActive == true);
            if (account == null) return Unauthorized();
            var ownsSubscription = await _db.CustomerSubscriptions.AnyAsync(x =>
                x.EnterpriseId == orderRow.EnterpriseId &&
                (x.Status == "Active" || x.Status == "Expired" || x.Status == "GracePeriod") &&
                x.Email.ToLower() == account.EmailAddress.ToLower());
            if (!ownsSubscription) return Forbid();

            var expected = HmacHex(_config["Razorpay:KeySecret"], orderRow.RazorpayOrderId + "|" + request.PaymentId);
            if (!FixedEquals(expected, request.Signature)) return BadRequest(new { message = "Payment signature validation failed." });
            var client = _clients.CreateClient(); var keyId = _config["Razorpay:KeyId"]; var secret = _config["Razorpay:KeySecret"];
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(keyId + ":" + secret)));
            var response = await client.GetAsync("https://api.razorpay.com/v1/payments/" + Uri.EscapeDataString(request.PaymentId));
            if (!response.IsSuccessStatusCode) return StatusCode(502, new { message = "Unable to confirm payment with Razorpay." });
            using (var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
            {
                var root = doc.RootElement;
                if (root.GetProperty("order_id").GetString() != orderRow.RazorpayOrderId ||
                    root.GetProperty("amount").GetInt64() != orderRow.AmountPaise ||
                    root.GetProperty("status").GetString() != "captured")
                    return BadRequest(new { message = "Payment is not captured or does not match this renewal order." });
            }
            var current = await _db.CustomerSubscriptions.Where(x => x.EnterpriseId == orderRow.EnterpriseId &&
                (x.Status == "Active" || x.Status == "Expired" || x.Status == "GracePeriod"))
                .OrderByDescending(x => x.PeriodEndUtc).FirstOrDefaultAsync();
            if (current == null) return Conflict(new { message = "The original subscription could not be found." });
            var now = DateTime.UtcNow;
            var baseDate = current.PeriodEndUtc.HasValue && current.PeriodEndUtc.Value > now ? current.PeriodEndUtc.Value : now;
            current.PlanCode = orderRow.PlanCode; current.StorageGb = orderRow.StorageGb; current.StorageMb = orderRow.StorageMb; current.AmountPaise = orderRow.AmountPaise;
            current.PendingPlanCode = null; current.PendingStorageGb = null; current.PendingStorageMb = null;
            current.PendingAmountPaise = null; current.PendingPlanEffectiveUtc = null;
            current.Status = "Active"; current.PaidUtc = now; current.PeriodEndUtc = baseDate.AddDays(30);
            orderRow.Status = "RenewalPaid"; orderRow.RazorpayPaymentId = request.PaymentId; orderRow.PaidUtc = now; orderRow.PeriodEndUtc = current.PeriodEndUtc;
            _db.SubscriptionPayments.Add(new SubscriptionPayment
            {
                SubscriptionId = orderRow.Id,
                RazorpayOrderId = orderRow.RazorpayOrderId,
                RazorpayPaymentId = request.PaymentId,
                AmountPaise = orderRow.AmountPaise,
                Status = "Captured",
                CreatedUtc = now,
                VerifiedUtc = now
            });
            await _db.SaveChangesAsync();
            return Ok(new { success = true, message = "Subscription renewed successfully.", periodEndUtc = current.PeriodEndUtc });
        }

        [Authorize, HttpGet("my-enterprises")]
        public async Task<IActionResult> MyEnterprises()
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity.Name;
            var account = await _db.loginAccount.FirstOrDefaultAsync(x => x.Username == username && x.IsActive == true);
            if (account == null) return Unauthorized();
            var rows = await (from link in _db.LoginAccountEnterPrise
                              join ent in _db.EnterPrise on link.EnterPriseID equals ent.EnterPriseID
                              where link.LoginAccountID == account.LoginAccountID && link.IsActive == true
                              select new { EnterPriseID = ent.EnterPriseID, EnterpriseName = ent.EnterpriseName }).ToListAsync();
            return Ok(rows);
        }

        // Lists the signed-in user's existing departments and department requests
        // across every enterprise to which the account is actively linked.
        [Authorize, HttpGet("my-departments")]
        public async Task<IActionResult> MyDepartments()
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity.Name;
            var account = await _db.loginAccount.FirstOrDefaultAsync(x => x.Username == username && x.IsActive == true);
            if (account == null) return Unauthorized();

            var enterpriseIds = await _db.LoginAccountEnterPrise
                .Where(x => x.LoginAccountID == account.LoginAccountID && x.IsActive == true)
                .Select(x => x.EnterPriseID)
                .Distinct()
                .ToListAsync();
            if (!enterpriseIds.Any()) return Ok(new object[0]);

            var departments = await (from d in _db.Department.AsNoTracking()
                                     join e in _db.EnterPrise.AsNoTracking() on d.EnterpriseId equals e.EnterPriseID
                                     where enterpriseIds.Contains(d.EnterpriseId)
                                     select new
                                     {
                                         id = d.DepartmenId,
                                         enterpriseId = d.EnterpriseId,
                                         enterpriseName = e.EnterpriseName,
                                         departmentName = d.DepartmentName,
                                         status = d.Isactive == true ? "Approved" : "Inactive",
                                         createdUtc = d.CreatedDate,
                                         requestId = (long?)null,
                                         reviewNotes = (string)null,
                                         itemType = "Department"
                                     }).ToListAsync();

            var requests = await (from r in _db.DepartmentCreationRequests.AsNoTracking()
                                  join e in _db.EnterPrise.AsNoTracking() on r.EnterpriseId equals e.EnterPriseID
                                  where enterpriseIds.Contains(r.EnterpriseId) && r.Status != "Approved"
                                  select new
                                  {
                                      id = r.Id,
                                      enterpriseId = r.EnterpriseId,
                                      enterpriseName = e.EnterpriseName,
                                      departmentName = r.DepartmentName,
                                      status = r.Status,
                                      createdUtc = r.CreatedUtc,
                                      requestId = (long?)r.Id,
                                      reviewNotes = r.ReviewNotes,
                                      itemType = "Request"
                                  }).ToListAsync();

            var result = new System.Collections.Generic.List<object>();
            result.AddRange(departments.Select(x => (object)new
            {
                x.id,
                x.enterpriseId,
                x.enterpriseName,
                x.departmentName,
                x.status,
                x.createdUtc,
                x.requestId,
                x.reviewNotes,
                x.itemType
            }));
            result.AddRange(requests.Select(x => (object)new
            {
                x.id,
                x.enterpriseId,
                x.enterpriseName,
                x.departmentName,
                x.status,
                x.createdUtc,
                x.requestId,
                x.reviewNotes,
                x.itemType
            }));
            return Ok(result);
        }

        [Authorize, HttpGet("my-requests")]
        public async Task<IActionResult> MyRequests()
        {
            var email = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity.Name;
            var subscriptions = await _db.CustomerSubscriptions.Where(x => x.Email == email).OrderByDescending(x => x.CreatedUtc).Select(x => new { x.Id, x.PlanCode, x.StorageGb, x.Status, x.CreatedUtc, x.PeriodEndUtc }).ToListAsync();
            var departments = await _db.DepartmentCreationRequests.Where(x => x.RequestedByLoginAccountId == _db.loginAccount.Where(a => a.Username == email).Select(a => a.LoginAccountID).FirstOrDefault()).OrderByDescending(x => x.CreatedUtc).ToListAsync();
            return Ok(new { subscriptions, departments });
        }

        // Product Admin: returns all enterprise subscriptions and dashboard totals.
        // Payment grouping is deliberately performed after materializing the rows because
        // EF Core 3.1 cannot translate GroupBy(...).OrderByDescending(...).FirstOrDefault().
        [Authorize, HttpGet("admin/enterprise-subscriptions")]
        public async Task<IActionResult> AdminEnterpriseSubscriptions()
        {
            if (!await IsSpecialUser()) return Forbid();

            var subscriptions = await _db.CustomerSubscriptions
                .AsNoTracking()
                .OrderByDescending(x => x.CreatedUtc)
                .ToListAsync();

            var enterpriseIds = subscriptions
                .Where(x => x.EnterpriseId.HasValue)
                .Select(x => x.EnterpriseId.Value)
                .Distinct()
                .ToList();

            var enterpriseNames = await _db.EnterPrise
                .AsNoTracking()
                .Where(x => enterpriseIds.Contains(x.EnterPriseID))
                .Select(x => new { x.EnterPriseID, x.EnterpriseName })
                .ToDictionaryAsync(x => x.EnterPriseID, x => x.EnterpriseName);

            var subscriptionIds = subscriptions.Select(x => x.Id).ToList();

            var paymentRows = await _db.SubscriptionPayments
                .AsNoTracking()
                .Where(x => subscriptionIds.Contains(x.SubscriptionId))
                .OrderByDescending(x => x.CreatedUtc)
                .ToListAsync();

            // Materialized in memory: latest payment per subscription.
            var latestPayments = paymentRows
                .GroupBy(x => x.SubscriptionId)
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderByDescending(p => p.CreatedUtc).First());

            var records = subscriptions.Select(x =>
            {
                SubscriptionPayment payment;
                latestPayments.TryGetValue(x.Id, out payment);

                string enterpriseName = null;
                if (x.EnterpriseId.HasValue)
                    enterpriseNames.TryGetValue(x.EnterpriseId.Value, out enterpriseName);

                return new
                {
                    subscriptionId = x.Id,
                    id = x.Id,
                    enterpriseId = x.EnterpriseId,
                    enterpriseName = enterpriseName,
                    email = x.Email,
                    planCode = x.PlanCode,
                    storageGb = x.StorageGb,
                    storageMb = x.StorageMb,
                    amountPaise = x.AmountPaise,
                    currency = x.Currency,
                    status = x.Status,
                    createdUtc = x.CreatedUtc,
                    paidUtc = x.PaidUtc,
                    periodEndUtc = x.PeriodEndUtc,
                    pendingPlanCode = x.PendingPlanCode,
                    pendingStorageGb = x.PendingStorageGb,
                    pendingStorageMb = x.PendingStorageMb,
                    pendingAmountPaise = x.PendingAmountPaise,
                    pendingPlanEffectiveUtc = x.PendingPlanEffectiveUtc,
                    latestPayment = payment == null ? null : new
                    {
                        id = payment.Id,
                        amountPaise = payment.AmountPaise,
                        status = payment.Status,
                        createdUtc = payment.CreatedUtc,
                        verifiedUtc = payment.VerifiedUtc,
                        razorpayPaymentId = payment.RazorpayPaymentId,
                        razorpayOrderId = payment.RazorpayOrderId
                    }
                };
            }).ToList();

            var activeCount = subscriptions.Count(x => x.Status == "Active");
            var expiredCount = subscriptions.Count(x => x.Status == "Expired");
            var pendingCount = subscriptions.Count(x =>
                x.Status == "PendingPayment" ||
                x.Status == "Paid" ||
                x.Status == "EnterprisePending" ||
                x.Status == "PaymentOrderFailed" ||
                x.Status == "GracePeriod");

            return Ok(new
            {
                totalSubscriptions = subscriptions.Count,
                active = activeCount,
                pending = pendingCount,
                expired = expiredCount,
                total = subscriptions.Count,
                activeCount = activeCount,
                pendingCount = pendingCount,
                expiredCount = expiredCount,
                activeSubscriptions = activeCount,
                pendingSubscriptions = pendingCount,
                pendingPaymentOrApproval = pendingCount,
                expiredSubscriptions = expiredCount,
                subscriptions = records,
                items = records
            });
        }

        [Authorize, HttpGet("admin/enterprise-requests")]
        public async Task<IActionResult> AdminEnterpriseRequests() { if (!await IsSpecialUser()) return Forbid(); return Ok(await _db.EnterpriseCreationRequests.OrderBy(x => x.CreatedUtc).Select(x => new { id = x.Id, subscriptionId = x.SubscriptionId, email = x.Email, enterpriseName = x.EnterpriseName, status = x.Status, createdUtc = x.CreatedUtc, reviewNotes = x.ReviewNotes }).ToListAsync()); }
        [Authorize, HttpPost("admin/enterprise-requests/{id:long}/approve")]
        public async Task<IActionResult> ApproveEnterprise(long id)
        {
            if (!await IsSpecialUser()) return Forbid();
            var req = await _db.EnterpriseCreationRequests.FirstOrDefaultAsync(x => x.Id == id && x.Status == "Pending"); if (req == null) return NotFound();
            var ownerEmail = (req.Email ?? string.Empty).Trim().ToLowerInvariant();
            if (await _db.loginAccount.AnyAsync(x =>
                (x.EmailAddress != null && x.EmailAddress.ToLower() == ownerEmail) ||
                (x.Username != null && x.Username.ToLower() == ownerEmail)))
                return Conflict(new { code = "EMAIL_ALREADY_REGISTERED", message = "This email address is already registered with DocFlexly. One user account can belong to only one enterprise." });
            if (!IsValidIndianMobile(req.CellPhone))
                return Conflict(new { code = "INVALID_MOBILE_NUMBER", message = "The enterprise request has an invalid mobile number. Ask the customer to submit a valid 10-digit Indian mobile number." });
            var ownerPhone = NormalizePhone(req.CellPhone);
            if (await _db.EnterPrise.AnyAsync(x => x.EmailAddress != null &&
                x.EmailAddress.Trim().ToLower() == ownerEmail))
                return Conflict(new { code = "EMAIL_ALREADY_REGISTERED", message = "This email address is already associated with an existing DocFlexly enterprise." });
            if (ownerPhone != "0" && await _db.EnterPrise.AnyAsync(x =>
                x.CellPhone != null && x.CellPhone.Replace("+", "").Replace("-", "").Replace("(", "").Replace(")", "").Replace(" ", "").Replace(".", "") == ownerPhone))
                return Conflict(new { code = "MOBILE_ALREADY_REGISTERED", message = "This mobile number is already associated with an existing DocFlexly enterprise." });
            // LoginAccount.MobileNumber is stored as BIGINT via an EF value converter.
            // Compare the normalized digits-only value directly; calling string Replace
            // on this converted property makes EF try to convert punctuation to Int64.
            if (ownerPhone != "0" && await _db.loginAccount.AnyAsync(x =>
                x.MobileNumber != null && x.MobileNumber == ownerPhone))
                return Conflict(new { code = "MOBILE_ALREADY_REGISTERED", message = "This mobile number is already registered with DocFlexly. Use a different number for this enterprise." });
            var enterprise = new EnterPrise { EnterpriseName = req.EnterpriseName, EnterpriseKey = Guid.NewGuid(), PrimaryAddressLine1 = req.PrimaryAddressLine1, PrimaryCity = req.PrimaryCity, PrimaryState = req.PrimaryState, PrimaryZip = req.PrimaryZip, CellPhone = req.CellPhone, EmailAddress = ownerEmail, IsActive = 1, CreatedDate = DateTimeOffset.UtcNow };
            _db.EnterPrise.Add(enterprise); await _db.SaveChangesAsync();
            var account = new LoginAccount { Username = ownerEmail, EmailAddress = ownerEmail, MobileNumber = ownerPhone, IsActive = false, IsSpecialUser = false, CreatedDate = DateTimeOffset.UtcNow, Password = "!PENDING-ACTIVATION!" };
            account.Password = _hasher.HashPassword(account, Guid.NewGuid().ToString("N") + "aA1!");
            _db.loginAccount.Add(account); await _db.SaveChangesAsync();
            _db.LoginAccountEnterPrise.Add(new LoginAccountEnterPrise { LoginAccountID = account.LoginAccountID, EnterPriseID = enterprise.EnterPriseID, IsActive = true });
            req.Status = "Approved"; req.EnterpriseId = enterprise.EnterPriseID; req.ReviewedUtc = DateTime.UtcNow;
            var subscription = await _db.CustomerSubscriptions.FindAsync(req.SubscriptionId); if (subscription != null) { subscription.Status = "Active"; subscription.EnterpriseId = enterprise.EnterPriseID; }
            var activationToken = CreateToken(); _db.AccountActivations.Add(new AccountActivation { LoginAccountId = account.LoginAccountID, TokenHash = Sha256(activationToken), ExpiresUtc = DateTime.UtcNow.AddHours(24), CreatedUtc = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            var emailSent = await SendActivationEmail(req.Email, activationToken);
            return Ok(new { message = "Enterprise approved and owner account created.", enterpriseId = enterprise.EnterPriseID, activationEmailSent = emailSent });
        }
        [Authorize, HttpPost("admin/enterprise-requests/{id:long}/resend-activation")]
        public async Task<IActionResult> ResendActivation(long id)
        {
            if (!await IsSpecialUser()) return Forbid();
            var req = await _db.EnterpriseCreationRequests.FirstOrDefaultAsync(x => x.Id == id && x.Status == "Approved"); if (req == null) return NotFound();
            var account = await _db.loginAccount.FirstOrDefaultAsync(x => x.EmailAddress == req.Email); if (account == null) return NotFound();
            var token = CreateToken(); _db.AccountActivations.Add(new AccountActivation { LoginAccountId = account.LoginAccountID, TokenHash = Sha256(token), ExpiresUtc = DateTime.UtcNow.AddHours(24), CreatedUtc = DateTime.UtcNow }); await _db.SaveChangesAsync();
            var sent = await SendActivationEmail(req.Email, token); return Ok(new { activationEmailSent = sent, message = sent ? "Activation email sent." : "Email could not be sent. Check SMTP configuration." });
        }

        [Authorize, HttpPost("admin/enterprise-requests/{id:long}/reject")]
        public async Task<IActionResult> RejectEnterprise(long id, [FromBody] ReviewInput input) { if (!await IsSpecialUser()) return Forbid(); var x = await _db.EnterpriseCreationRequests.FindAsync(id); if (x == null) return NotFound(); x.Status = "Rejected"; x.ReviewNotes = input?.Notes; x.ReviewedUtc = DateTime.UtcNow; var subscription = await _db.CustomerSubscriptions.FindAsync(x.SubscriptionId); if (subscription != null) subscription.Status = "Rejected"; await _db.SaveChangesAsync(); return Ok(); }

        [Authorize, HttpGet("admin/department-requests")]
        public async Task<IActionResult> AdminDepartmentRequests() { if (!await IsSpecialUser()) return Forbid(); return Ok(await _db.DepartmentCreationRequests.OrderBy(x => x.CreatedUtc).Select(x => new { id = x.Id, enterpriseId = x.EnterpriseId, departmentName = x.DepartmentName, status = x.Status, createdUtc = x.CreatedUtc, reviewNotes = x.ReviewNotes }).ToListAsync()); }
        [Authorize, HttpPost("admin/department-requests/{id:long}/approve")]
        public async Task<IActionResult> ApproveDepartment(long id)
        {
            if (!await IsSpecialUser()) return Forbid();

            var req = await _db.DepartmentCreationRequests
                .FirstOrDefaultAsync(x => x.Id == id && x.Status == "Pending");
            if (req == null) return NotFound();

            // Resolve the primary subscriber from the enterprise's subscription email.
            // Team members may request departments, but the subscriber must always
            // receive access to every approved department in their enterprise.
            var subscription = await _db.CustomerSubscriptions
                .Where(x => x.EnterpriseId == req.EnterpriseId
                    && (x.Status == "Active" || x.Status == "GracePeriod" || x.Status == "Expired"))
                .OrderByDescending(x => x.PeriodEndUtc)
                .ThenByDescending(x => x.Id)
                .FirstOrDefaultAsync();

            if (subscription == null || string.IsNullOrWhiteSpace(subscription.Email))
                return BadRequest(new { message = "The enterprise's primary subscription could not be found. The department was not created." });

            var ownerEmail = subscription.Email.Trim().ToLower();
            var owner = await _db.loginAccount.FirstOrDefaultAsync(x =>
                x.IsActive == true && x.EmailAddress != null && x.EmailAddress.Trim().ToLower() == ownerEmail);
            if (owner == null)
                return BadRequest(new { message = "The primary subscriber account could not be found. The department was not created." });

            var requester = await _db.loginAccount.FirstOrDefaultAsync(x =>
                x.LoginAccountID == req.RequestedByLoginAccountId && x.IsActive == true);
            if (requester == null)
                return BadRequest(new { message = "The requesting team member is no longer active. The department was not created." });

            // Ensure both the requester and primary subscriber remain active members
            // of this enterprise, then grant both access to the new department.
            var enterpriseUserIds = new[] { requester.LoginAccountID, owner.LoginAccountID }.Distinct().ToArray();
            foreach (var userId in enterpriseUserIds)
            {
                var enterpriseLink = await _db.LoginAccountEnterPrise.FirstOrDefaultAsync(x =>
                    x.LoginAccountID == userId && x.EnterPriseID == req.EnterpriseId);
                if (enterpriseLink == null)
                    _db.LoginAccountEnterPrise.Add(new LoginAccountEnterPrise { LoginAccountID = userId, EnterPriseID = req.EnterpriseId, IsActive = true });
                else
                    enterpriseLink.IsActive = true;
            }

            var dept = new Department
            {
                EnterpriseId = req.EnterpriseId,
                DepartmentName = req.DepartmentName,
                DepartmentColor = req.DepartmentColor,
                Isactive = true,
                CreatedDate = DateTimeOffset.UtcNow
            };
            _db.Department.Add(dept);
            await _db.SaveChangesAsync();

            foreach (var userId in enterpriseUserIds)
            {
                var assignment = await _db.LoginAccountDepartment.FirstOrDefaultAsync(x =>
                    x.LoginAccountID == userId && x.DepartmentID == dept.DepartmenId);
                if (assignment == null)
                    _db.LoginAccountDepartment.Add(new LoginAccountDepartment { LoginAccountID = userId, DepartmentID = dept.DepartmenId, IsActive = true });
                else
                    assignment.IsActive = true;
            }

            req.DepartmentId = dept.DepartmenId;
            req.Status = "Approved";
            req.ReviewedUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            var emailSent = await NotifyDepartmentRequestAsync(req, "Approved", null, dept.DepartmentName);
            return Ok(new
            {
                departmentId = dept.DepartmenId,
                emailSent,
                message = emailSent
                    ? "Department approved, linked to the requesting member and primary subscriber, and email notifications sent."
                    : "Department approved and linked successfully, but notification emails could not be sent. Check SMTP settings."
            });
        }

        [Authorize, HttpPost("admin/department-requests/{id:long}/reject")]
        public async Task<IActionResult> RejectDepartment(long id, [FromBody] ReviewInput input)
        {
            if (!await IsSpecialUser()) return Forbid();
            var request = await _db.DepartmentCreationRequests.FirstOrDefaultAsync(x => x.Id == id);
            if (request == null) return NotFound();
            if (request.Status != "Pending")
                return BadRequest(new { message = "Only pending department requests can be rejected." });

            request.Status = "Rejected";
            request.ReviewNotes = input?.Notes;
            request.ReviewedUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            var emailSent = await NotifyDepartmentRequestAsync(request, "Rejected", request.ReviewNotes);
            return Ok(new
            {
                emailSent,
                message = emailSent
                    ? "Department request rejected and notification emails sent."
                    : "Department request rejected, but notification emails could not be sent. Check SMTP settings."
            });
        }


        // Team membership is managed only by the primary subscriber (the account
        // whose email owns the enterprise subscription). Product Admin retains oversight.
        private async Task<(LoginAccount account, CustomerSubscription subscription)> GetTeamOwnerContext(long enterpriseId)
        {
            // Resolve the signed-in account from the authenticated username claim.
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(username))
                return (null, null);

            var normalizedUsername = username.Trim().ToLowerInvariant();
            var account = await _db.loginAccount.FirstOrDefaultAsync(x =>
                x.Username != null && x.Username.Trim().ToLower() == normalizedUsername &&
                x.IsActive == true);
            if (account == null)
                return (null, null);

            // IMPORTANT: Find the enterprise subscription by EnterpriseId first.
            // Do not filter this query using account.EmailAddress: that value is the
            // signed-in account email, while CustomerSubscriptions.Email is the
            // primary subscriber/billing email. They are separate identity checks.
            var subscription = await _db.CustomerSubscriptions
                .AsNoTracking()
                .Where(x => x.EnterpriseId == enterpriseId && x.Email != null &&
                    (x.Status == "Active" || x.Status == "GracePeriod" || x.Status == "Expired"))
                .OrderByDescending(x => x.PeriodEndUtc)
                .ThenByDescending(x => x.Id)
                .FirstOrDefaultAsync();

            if (subscription == null)
                return (account, null);

            // Preserve the existing seven-day subscription grace policy.
            if (subscription.PeriodEndUtc.HasValue &&
                subscription.PeriodEndUtc.Value.AddDays(7) < DateTime.UtcNow)
                return (account, null);

            return (account, subscription);
        }

        private static bool IsPrimarySubscriber(LoginAccount account, CustomerSubscription subscription)
        {
            var accountEmail = (account?.EmailAddress ?? string.Empty).Trim();
            var subscriberEmail = (subscription?.Email ?? string.Empty).Trim();
            return accountEmail.Length > 0 && subscriberEmail.Length > 0 &&
                string.Equals(accountEmail, subscriberEmail, StringComparison.OrdinalIgnoreCase);
        }

        // Issue a short-lived, read-only session for the selected team member.
        [Authorize, HttpPost("team/{memberId:long}/view-as")]
        public async Task<IActionResult> ViewAsTeamMember(long memberId, [FromQuery] long enterpriseId)
        {
            if (enterpriseId <= 0 || memberId <= 0) return BadRequest(new { message = "A valid enterprise and team member are required." });
            var context = await GetTeamOwnerContext(enterpriseId);
            if (context.account == null) return Unauthorized();
            if (context.subscription == null) return Forbid();
            if (!IsPrimarySubscriber(context.account, context.subscription)) return Forbid();

            // Only the primary subscriber (identified by the enterprise subscription email) may start this session.

            var ownerLink = await _db.LoginAccountEnterPrise.AnyAsync(x =>
                x.LoginAccountID == context.account.LoginAccountID && x.EnterPriseID == enterpriseId && x.IsActive == true);
            if (!ownerLink) return Forbid();
            if (memberId == context.account.LoginAccountID)
                return BadRequest(new { message = "You are already signed in as the primary subscriber." });

            var member = await _db.loginAccount.FirstOrDefaultAsync(x =>
                x.LoginAccountID == memberId && x.IsActive == true);
            if (member == null) return NotFound(new { message = "Active team member not found." });

            var memberLink = await _db.LoginAccountEnterPrise.AnyAsync(x =>
                x.LoginAccountID == memberId && x.EnterPriseID == enterpriseId && x.IsActive == true);
            if (!memberLink) return Forbid();

            var assignedDepartmentIds = await _db.LoginAccountDepartment
                .Where(x => x.LoginAccountID == memberId && x.IsActive == true)
                .Join(_db.Department, a => a.DepartmentID, d => d.DepartmenId,
                    (a, d) => new { a.DepartmentID, d.EnterpriseId, d.Isactive })
                .Where(x => x.EnterpriseId == enterpriseId && x.Isactive == true)
                .Select(x => x.DepartmentID).Distinct().ToListAsync();
            if (assignedDepartmentIds.Count == 0)
                return Conflict(new { message = "This member has no active department access to preview." });

            var secret = _config["JWT:Secret"];
            if (string.IsNullOrWhiteSpace(secret))
                return StatusCode(500, new { message = "View-as session is unavailable." });

            var claims = new[]
            {
                new Claim(ClaimTypes.Name, member.Username),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim("df_view_as", "true"),
                new Claim("df_view_as_owner", context.account.Username),
                new Claim("df_view_as_owner_id", context.account.LoginAccountID.ToString()),
                new Claim("df_view_as_enterprise", enterpriseId.ToString()),
                new Claim("df_view_as_read_only", "true")
            };
            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
            var jwt = new JwtSecurityToken(
                issuer: _config["JWT:ValidIssuer"],
                audience: _config["JWT:ValidAudience"],
                expires: DateTime.UtcNow.AddMinutes(30),
                claims: claims,
                signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

            _db.TeamViewAsAudits.Add(new TeamViewAsAudit
            {
                OwnerLoginAccountId = context.account.LoginAccountID,
                MemberLoginAccountId = member.LoginAccountID,
                EnterpriseId = enterpriseId,
                StartedUtc = DateTime.UtcNow,
                ExpiresUtc = jwt.ValidTo,
                IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString()
            });
            await _db.SaveChangesAsync();

            return Ok(new
            {
                token = new JwtSecurityTokenHandler().WriteToken(jwt),
                expiration = jwt.ValidTo,
                username = member.Username,
                userid = member.LoginAccountID,
                displayName = member.DisplayName,
                email = member.EmailAddress,
                enterpriseId,
                enterpriseName = await _db.EnterPrise.Where(x => x.EnterPriseID == enterpriseId)
                    .Select(x => x.EnterpriseName).FirstOrDefaultAsync(),
                departmentIds = assignedDepartmentIds,
                isViewAsSession = true,
                readOnly = true,
                viewedBy = context.account.Username
            });
        }

        [Authorize, HttpGet("team")]
        public async Task<IActionResult> GetTeam([FromQuery] long enterpriseId)
        {
            if (enterpriseId <= 0) return BadRequest(new { message = "Select an enterprise." });
            var context = await GetTeamOwnerContext(enterpriseId);
            if (context.account == null) return Unauthorized();
            if (context.subscription == null) return Forbid();
            if (!IsPrimarySubscriber(context.account, context.subscription)) return Forbid();
            var ownerMembership = await _db.LoginAccountEnterPrise.AnyAsync(x =>
                x.LoginAccountID == context.account.LoginAccountID && x.EnterPriseID == enterpriseId && x.IsActive == true);
            if (!ownerMembership) return Forbid();

            var members = await (from link in _db.LoginAccountEnterPrise
                                 join user in _db.loginAccount on link.LoginAccountID equals user.LoginAccountID
                                 where link.EnterPriseID == enterpriseId && link.IsActive == true
                                 orderby user.LoginAccountID
                                 select new
                                 {
                                     loginAccountId = user.LoginAccountID,
                                     name = user.DisplayName,
                                     email = user.EmailAddress,
                                     mobileNumber = user.MobileNumber,
                                     isActive = user.IsActive,
                                     isOwner = user.LoginAccountID == context.account.LoginAccountID
                                 }).ToListAsync();
            var memberIds = members.Select(x => x.loginAccountId).ToList();
            var assignments = await _db.LoginAccountDepartment
                .Where(x => memberIds.Contains(x.LoginAccountID) && x.IsActive == true)
                .Select(x => new { x.LoginAccountID, x.DepartmentID }).ToListAsync();
            var departments = await _db.Department
                .Where(x => x.EnterpriseId == enterpriseId && x.Isactive == true)
                .Select(x => new { departmentId = x.DepartmenId, departmentName = x.DepartmentName })
                .ToListAsync();
            var result = members.Select(m => new {
                m.loginAccountId,
                m.name,
                m.email,
                m.mobileNumber,
                m.isActive,
                m.isOwner,
                departmentIds = assignments.Where(a => a.LoginAccountID == m.loginAccountId).Select(a => a.DepartmentID).ToArray()
            }).ToList();
            return Ok(new
            {
                enterpriseId,
                subscriptionId = context.subscription.Id,
                planCode = context.subscription.PlanCode,
                storageGb = context.subscription.StorageGb,
                storageMb = context.subscription.StorageMb,
                periodEndUtc = context.subscription.PeriodEndUtc,
                memberLimit = 6,
                memberCount = result.Count,
                remainingSlots = Math.Max(0, 6 - result.Count),
                owner = context.account.EmailAddress,
                departments,
                members = result
            });
        }

        [Authorize, HttpPost("team/invite")]
        public async Task<IActionResult> InviteTeamMember([FromBody] TeamInviteRequest request)
        {
            if (request == null || request.EnterpriseId <= 0 ||
                string.IsNullOrWhiteSpace(request.Name) ||
                !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(request.Email))
                return BadRequest(new { message = "Enter the member's name and a valid email address." });

            var context = await GetTeamOwnerContext(request.EnterpriseId);
            if (context.account == null) return Unauthorized();
            if (context.subscription == null) return Forbid();
            if (!IsPrimarySubscriber(context.account, context.subscription)) return Forbid();
            var ownerMembership = await _db.LoginAccountEnterPrise.AnyAsync(x =>
                x.LoginAccountID == context.account.LoginAccountID &&
                x.EnterPriseID == request.EnterpriseId && x.IsActive == true);
            if (!ownerMembership) return Forbid();

            var email = request.Email.Trim().ToLowerInvariant();
            if (email.Length > 254 ||
                !System.Text.RegularExpressions.Regex.IsMatch(
                    email,
                    @"^[A-Z0-9.!#$%&'*+/=?^_`{|}~-]+@[A-Z0-9](?:[A-Z0-9-]{0,61}[A-Z0-9])?(?:\.[A-Z0-9](?:[A-Z0-9-]{0,61}[A-Z0-9])?)+$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return BadRequest(new { message = "Enter a valid work email address, for example name@company.com." });

            if (string.Equals(email, (context.account.EmailAddress ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                return Conflict(new { message = "This is already the primary subscriber's email address." });

            var existingAccount = await _db.loginAccount.FirstOrDefaultAsync(x =>
                x.EmailAddress.ToLower() == email || x.Username.ToLower() == email);
            if (existingAccount != null)
            {
                var alreadyInThisEnterprise = await _db.LoginAccountEnterPrise.AnyAsync(x =>
                    x.LoginAccountID == existingAccount.LoginAccountID &&
                    x.EnterPriseID == request.EnterpriseId && x.IsActive == true);

                return Conflict(new
                {
                    code = alreadyInThisEnterprise ? "EMAIL_ALREADY_IN_ENTERPRISE" : "EMAIL_ALREADY_REGISTERED",
                    message = alreadyInThisEnterprise
                        ? "This email is already linked to your enterprise. Check the Team members list."
                        : "This email is already registered with another enterprise. A DocFlexly user account can belong to only one enterprise."
                });
            }

            if (!string.IsNullOrWhiteSpace(request.MobileNumber) && !IsValidIndianMobile(request.MobileNumber))
                return BadRequest(new { code = "INVALID_MOBILE_NUMBER", message = "Enter a valid 10-digit Indian mobile number starting with 6, 7, 8 or 9, or leave it blank." });
            var normalizedMobile = NormalizePhone(request.MobileNumber);
            if (!string.IsNullOrWhiteSpace(request.MobileNumber) && normalizedMobile != "0")
            {
                var existingPhone = await _db.loginAccount.AnyAsync(x =>
                    x.MobileNumber != null && x.MobileNumber == normalizedMobile);
                if (existingPhone)
                    return Conflict(new
                    {
                        code = "MOBILE_ALREADY_REGISTERED",
                        message = "This mobile number is already registered with DocFlexly. A mobile number can belong to only one user account."
                    });
            }

            var currentCount = await _db.LoginAccountEnterPrise.CountAsync(x =>
                x.EnterPriseID == request.EnterpriseId && x.IsActive == true);
            if (currentCount >= 6)
                return Conflict(new { message = "Your subscription allows a maximum of 6 users, including the primary subscriber." });

            var departmentIds = (request.DepartmentIds ?? new long[0]).Distinct().ToArray();
            if (departmentIds.Length == 0)
                return BadRequest(new { message = "Assign the new member to at least one department." });
            var validDepartmentIds = await _db.Department
                .Where(x => x.EnterpriseId == request.EnterpriseId && x.Isactive == true &&
                    departmentIds.Contains(x.DepartmenId))
                .Select(x => x.DepartmenId).ToListAsync();
            if (validDepartmentIds.Count != departmentIds.Length)
                return BadRequest(new { message = "One or more selected departments are invalid for this enterprise." });

            var account = new LoginAccount
            {
                Username = email,
                EmailAddress = email,
                DisplayName = request.Name.Trim(),
                MobileNumber = NormalizePhone(request.MobileNumber),
                IsActive = false,
                IsSpecialUser = false,
                IsSuperAdmin = false,
                CreatedDate = DateTimeOffset.UtcNow,
                Password = "!PENDING-ACTIVATION!"
            };
            account.Password = _hasher.HashPassword(account, Guid.NewGuid().ToString("N") + "aA1!");
            _db.loginAccount.Add(account);
            await _db.SaveChangesAsync();

            _db.LoginAccountEnterPrise.Add(new LoginAccountEnterPrise
            {
                LoginAccountID = account.LoginAccountID,
                EnterPriseID = request.EnterpriseId,
                IsActive = true
            });
            foreach (var departmentId in validDepartmentIds)
                _db.LoginAccountDepartment.Add(new LoginAccountDepartment
                {
                    LoginAccountID = account.LoginAccountID,
                    DepartmentID = departmentId,
                    IsActive = true
                });

            var token = CreateToken();
            _db.AccountActivations.Add(new AccountActivation
            {
                LoginAccountId = account.LoginAccountID,
                TokenHash = Sha256(token),
                ExpiresUtc = DateTime.UtcNow.AddHours(24),
                CreatedUtc = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();

            var baseUrl = (_config["Email:FrontendBaseUrl"] ?? "https://docflexly.com").TrimEnd('/');
            var activationLink = baseUrl + "/activate-account?token=" + Uri.EscapeDataString(token);
            var body = "You have been invited to join " + (await _db.EnterPrise
                .Where(x => x.EnterPriseID == request.EnterpriseId)
                .Select(x => x.EnterpriseName).FirstOrDefaultAsync()) +
                " on DocFlexly. Set your password using this secure link (valid for 24 hours):\r\n" + activationLink;
            _db.AuditLogs.Add(new AuditLog {
                EnterpriseId = request.EnterpriseId, ActorLoginAccountId = context.account.LoginAccountID,
                ActorName = context.account.DisplayName ?? context.account.Username,
                Action = "Invite member", Category = "Team", EntityType = "Team member",
                EntityName = account.DisplayName ?? account.Username, Details = "Team member invited and department access assigned.",
                OccurredUtc = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
            var emailSent = await SendEmailAsync(email, "Your DocFlexly team invitation", body);
            return Ok(new
            {
                message = emailSent ? "Invitation sent." : "The member was added, but the invitation email could not be sent. Resend activation after checking SMTP settings.",
                emailSent,
                loginAccountId = account.LoginAccountID
            });
        }

        [Authorize, HttpPut("team/{memberId:long}/departments")]
        public async Task<IActionResult> UpdateTeamMemberDepartments(long memberId, [FromBody] TeamDepartmentUpdateRequest request)
        {
            if (request == null || request.EnterpriseId <= 0) return BadRequest();
            var context = await GetTeamOwnerContext(request.EnterpriseId);
            if (context.account == null) return Unauthorized();
            if (context.subscription == null) return Forbid();
            if (!IsPrimarySubscriber(context.account, context.subscription)) return Forbid();
            if (!await _db.LoginAccountEnterPrise.AnyAsync(x =>
                x.LoginAccountID == context.account.LoginAccountID && x.EnterPriseID == request.EnterpriseId && x.IsActive == true))
                return Forbid();
            if (memberId == context.account.LoginAccountID) return BadRequest(new { message = "The owner's department access is managed separately." });
            var memberLink = await _db.LoginAccountEnterPrise.FirstOrDefaultAsync(x =>
                x.LoginAccountID == memberId && x.EnterPriseID == request.EnterpriseId && x.IsActive == true);
            if (memberLink == null) return NotFound();
            var ids = (request.DepartmentIds ?? new long[0]).Distinct().ToArray();
            if (ids.Length == 0) return BadRequest(new { message = "Assign at least one department." });
            var valid = await _db.Department.Where(x => x.EnterpriseId == request.EnterpriseId &&
                x.Isactive == true && ids.Contains(x.DepartmenId)).Select(x => x.DepartmenId).ToListAsync();
            if (valid.Count != ids.Length) return BadRequest(new { message = "Invalid department selection." });
            var enterpriseDepartmentIds = await _db.Department
                .Where(x => x.EnterpriseId == request.EnterpriseId)
                .Select(x => x.DepartmenId).ToListAsync();
            var existing = await _db.LoginAccountDepartment
                .Where(x => x.LoginAccountID == memberId && enterpriseDepartmentIds.Contains(x.DepartmentID))
                .ToListAsync();
            foreach (var row in existing) row.IsActive = ids.Contains(row.DepartmentID);
            foreach (var id in ids.Where(id => !existing.Any(x => x.DepartmentID == id)))
                _db.LoginAccountDepartment.Add(new LoginAccountDepartment { LoginAccountID = memberId, DepartmentID = id, IsActive = true });
            await _db.SaveChangesAsync();
            var memberName = await _db.loginAccount.AsNoTracking().Where(x => x.LoginAccountID == memberId)
                .Select(x => x.DisplayName ?? x.Username).FirstOrDefaultAsync();
            _db.AuditLogs.Add(new AuditLog {
                EnterpriseId = request.EnterpriseId, ActorLoginAccountId = context.account.LoginAccountID,
                ActorName = context.account.DisplayName ?? context.account.Username,
                Action = "Update access", Category = "Team", EntityType = "Team member",
                EntityName = memberName, Details = "Team member department access updated.",
                OccurredUtc = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
            return Ok(new { message = "Department access updated." });
        }

        [Authorize, HttpDelete("team/{memberId:long}")]
        public async Task<IActionResult> RemoveTeamMember(long memberId, [FromQuery] long enterpriseId)
        {
            if (enterpriseId <= 0) return BadRequest(new { message = "A valid enterprise is required." });

            var context = await GetTeamOwnerContext(enterpriseId);
            if (context.account == null) return Unauthorized();
            if (context.subscription == null) return Forbid();
            if (!IsPrimarySubscriber(context.account, context.subscription)) return Forbid();

            var ownerMembership = await _db.LoginAccountEnterPrise.AnyAsync(x =>
                x.LoginAccountID == context.account.LoginAccountID &&
                x.EnterPriseID == enterpriseId && x.IsActive == true);
            if (!ownerMembership) return Forbid();

            if (memberId == context.account.LoginAccountID)
                return BadRequest(new { message = "The primary subscriber cannot remove themselves." });

            var member = await _db.loginAccount.FirstOrDefaultAsync(x => x.LoginAccountID == memberId);
            if (member == null) return NotFound(new { message = "The team member account was not found." });

            var memberLink = await _db.LoginAccountEnterPrise.FirstOrDefaultAsync(x =>
                x.LoginAccountID == memberId && x.EnterPriseID == enterpriseId && x.IsActive == true);
            if (memberLink == null) return NotFound(new { message = "This user is not an active member of the selected enterprise." });

            if (member.IsSuperAdmin == true)
                return BadRequest(new { message = "A Product Admin account cannot be removed as a team member." });

            // Do not delete an account that owns a subscription. Team invitations create
            // standalone member accounts, but this guard protects accounts with billing history.
            var ownsSubscription = !string.IsNullOrWhiteSpace(member.EmailAddress) &&
                await _db.CustomerSubscriptions.AnyAsync(x =>
                    x.Email.ToLower() == member.EmailAddress.ToLower());

            // If the user is also actively linked to another enterprise, remove only this
            // enterprise membership. Their global login must remain available there.
            var otherActiveEnterpriseIds = await _db.LoginAccountEnterPrise
                .Where(x => x.LoginAccountID == memberId && x.EnterPriseID != enterpriseId && x.IsActive == true)
                .Select(x => x.EnterPriseID)
                .Distinct()
                .ToListAsync();

            var executionStrategy = _db.Database.CreateExecutionStrategy();
            return await executionStrategy.ExecuteAsync(async () =>
            {
                using (var transaction = await _db.Database.BeginTransactionAsync())
                {
                    if (otherActiveEnterpriseIds.Count > 0 || ownsSubscription)
                    {
                        memberLink.IsActive = false;

                        var enterpriseDepartmentIds = await _db.Department
                            .Where(x => x.EnterpriseId == enterpriseId)
                            .Select(x => x.DepartmenId)
                            .ToListAsync();

                        var currentEnterpriseAssignments = await _db.LoginAccountDepartment
                            .Where(x => x.LoginAccountID == memberId && enterpriseDepartmentIds.Contains(x.DepartmentID))
                            .ToListAsync();

                        foreach (var assignment in currentEnterpriseAssignments)
                            assignment.IsActive = false;

                        _db.AuditLogs.Add(new AuditLog {
                            EnterpriseId = enterpriseId, ActorLoginAccountId = context.account.LoginAccountID,
                            ActorName = context.account.DisplayName ?? context.account.Username,
                            Action = "Remove member", Category = "Team", EntityType = "Team member",
                            EntityName = member.DisplayName ?? member.Username,
                            Details = "Team member removed from enterprise; login account retained.",
                            OccurredUtc = DateTime.UtcNow
                        });
                        await _db.SaveChangesAsync();
                        await transaction.CommitAsync();

                        return Ok(new
                        {
                            accountDeleted = false,
                            message = ownsSubscription
                                ? "The member has been removed from this enterprise. Their login account was retained because it has subscription records. Enterprise documents were retained."
                                : "The member has been removed from this enterprise. Their login account was retained because they still belong to another enterprise. Enterprise documents were retained."
                        });
                    }

                    // This is a standalone team account with no other active enterprise membership
                    // and no subscription ownership. Remove account-linked access/activation data.
                    var allDepartmentAssignments = await _db.LoginAccountDepartment
                        .Where(x => x.LoginAccountID == memberId).ToListAsync();
                    _db.LoginAccountDepartment.RemoveRange(allDepartmentAssignments);

                    var allEnterpriseLinks = await _db.LoginAccountEnterPrise
                        .Where(x => x.LoginAccountID == memberId).ToListAsync();
                    _db.LoginAccountEnterPrise.RemoveRange(allEnterpriseLinks);

                    var activations = await _db.AccountActivations
                        .Where(x => x.LoginAccountId == memberId).ToListAsync();
                    _db.AccountActivations.RemoveRange(activations);

                    // Preserve historical search analytics while removing the link to the deleted login.
                    var searchHistory = await _db.DocumentSearchHistory
                        .Where(x => x.UserID == memberId).ToListAsync();
                    foreach (var history in searchHistory)
                        history.UserID = null;

                    // Intentionally retain FileContent.Createdby, department request history and
                    // TeamViewAsAudit IDs as historical attribution. No document/blob is deleted.
                    // Save dependent rows first. The SQL FK from LoginAccountEnterPrise to
                    // LoginAccount is restrictive, and this relationship is not guaranteed to
                    // be ordered by EF in the same SaveChanges batch in this legacy model.
                    await _db.SaveChangesAsync();

                    // Delete the principal account only after all account-link rows have been
                    // removed successfully. Both saves remain inside the same transaction.
                    _db.loginAccount.Remove(member);
                    _db.AuditLogs.Add(new AuditLog {
                        EnterpriseId = enterpriseId, ActorLoginAccountId = context.account.LoginAccountID,
                        ActorName = context.account.DisplayName ?? context.account.Username,
                        Action = "Remove member", Category = "Team", EntityType = "Team member",
                        EntityName = member.DisplayName ?? member.Username,
                        Details = "Team member and standalone account removed.",
                        OccurredUtc = DateTime.UtcNow
                    });
                    await _db.SaveChangesAsync();
                    await transaction.CommitAsync();

                    return Ok(new
                    {
                        accountDeleted = true,
                        message = "The team member's login account and access records were permanently deleted. Enterprise documents and historical activity were retained."
                    });
                }
            });
        }

        [Authorize, HttpPost("team/{memberId:long}/resend-activation")]
        public async Task<IActionResult> ResendTeamActivation(long memberId, [FromQuery] long enterpriseId)
        {
            var context = await GetTeamOwnerContext(enterpriseId);
            if (context.account == null) return Unauthorized();
            if (context.subscription == null) return Forbid();
            if (!IsPrimarySubscriber(context.account, context.subscription)) return Forbid();
            if (!await _db.LoginAccountEnterPrise.AnyAsync(x =>
                x.LoginAccountID == context.account.LoginAccountID && x.EnterPriseID == enterpriseId && x.IsActive == true))
                return Forbid();
            var member = await _db.loginAccount.FirstOrDefaultAsync(x => x.LoginAccountID == memberId && x.IsActive == false);
            if (member == null || !await _db.LoginAccountEnterPrise.AnyAsync(x =>
                x.LoginAccountID == memberId && x.EnterPriseID == enterpriseId && x.IsActive == true)) return NotFound();
            var token = CreateToken();
            _db.AccountActivations.Add(new AccountActivation
            {
                LoginAccountId = memberId,
                TokenHash = Sha256(token),
                ExpiresUtc = DateTime.UtcNow.AddHours(24),
                CreatedUtc = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
            var baseUrl = (_config["Email:FrontendBaseUrl"] ?? "https://docflexly.com").TrimEnd('/');
            var link = baseUrl + "/activate-account?token=" + Uri.EscapeDataString(token);
            var sent = await SendEmailAsync(member.EmailAddress, "Your DocFlexly team invitation",
                "You have been invited to join DocFlexly. Activate your account using this secure link (valid for 24 hours):\r\n" + link);
            return Ok(new { emailSent = sent, message = sent ? "Activation email sent." : "Unable to send activation email. Check SMTP settings." });
        }

        [AllowAnonymous, HttpPost("activate-account")]
        public async Task<IActionResult> ActivateAccount([FromBody] ActivateAccountInput input)
        {
            if (input == null || string.IsNullOrWhiteSpace(input.Token) || !PasswordPolicy.IsValid(input.Password)) return BadRequest(new { message = PasswordPolicy.RequirementMessage });
            var hash = Sha256(input.Token); var activation = await _db.AccountActivations.FirstOrDefaultAsync(x => x.TokenHash == hash && x.UsedUtc == null && x.ExpiresUtc > DateTime.UtcNow);
            if (activation == null) return BadRequest(new { message = "Activation link is invalid or expired. Request a new activation email." });
            var account = await _db.loginAccount.FindAsync(activation.LoginAccountId); if (account == null) return NotFound();
            account.Password = _hasher.HashPassword(account, input.Password); account.IsActive = true; activation.UsedUtc = DateTime.UtcNow; await _db.SaveChangesAsync();
            return Ok(new { message = "Account activated. You can now sign in." });
        }

        private async Task<bool> IsSpecialUser() { var u = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity.Name; return !string.IsNullOrWhiteSpace(u) && await _db.loginAccount.AnyAsync(x => x.Username == u && x.IsActive == true && x.IsSpecialUser == true); }
        /// <summary>
        /// Sends department-request lifecycle notifications. The primary subscriber is
        /// notified when a request is submitted; both subscriber and requester are
        /// notified when the request is approved or rejected.
        /// </summary>
        private async Task<bool> NotifyDepartmentRequestAsync(
            DepartmentCreationRequest request, string status, string reviewNotes, string createdDepartmentName = null)
        {
            try
            {
                var enterpriseName = await _db.EnterPrise
                    .Where(x => x.EnterPriseID == request.EnterpriseId)
                    .Select(x => x.EnterpriseName)
                    .FirstOrDefaultAsync() ?? "your enterprise";

                var subscription = await _db.CustomerSubscriptions
                    .Where(x => x.EnterpriseId == request.EnterpriseId &&
                        (x.Status == "Active" || x.Status == "GracePeriod" ||
                         x.Status == "Expired" || x.Status == "Paid"))
                    .OrderByDescending(x => x.PeriodEndUtc)
                    .ThenByDescending(x => x.Id)
                    .FirstOrDefaultAsync();

                var requester = await _db.loginAccount
                    .FirstOrDefaultAsync(x => x.LoginAccountID == request.RequestedByLoginAccountId);

                var recipients = new System.Collections.Generic.List<string>();
                if (!string.IsNullOrWhiteSpace(subscription?.Email))
                    recipients.Add(subscription.Email.Trim());

                // Confirm submission to requester; on approval/rejection notify requester too.
                if (!string.IsNullOrWhiteSpace(requester?.EmailAddress))
                    recipients.Add(requester.EmailAddress.Trim());

                recipients = recipients
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (recipients.Count == 0)
                {
                    _logger.LogWarning("No email recipients found for department request {RequestId}.", request.Id);
                    return false;
                }

                var subject = status == "Submitted"
                    ? "DocFlexly: Department request submitted"
                    : status == "Approved"
                        ? "DocFlexly: Department request approved"
                        : "DocFlexly: Department request update";

                var body = new StringBuilder();
                body.AppendLine("Hello,");
                body.AppendLine();
                body.AppendLine("There is an update to a department request for " + enterpriseName + ".");
                body.AppendLine();
                body.AppendLine("Department: " + request.DepartmentName);
                body.AppendLine("Requested by: " + (requester?.EmailAddress ?? "Enterprise user"));
                body.AppendLine("Status: " + status);
                if (status == "Approved")
                    body.AppendLine("The department is now available in the enterprise workspace" +
                        (string.IsNullOrWhiteSpace(createdDepartmentName) ? "." : " as " + createdDepartmentName + "."));
                if (status == "Rejected" && !string.IsNullOrWhiteSpace(reviewNotes))
                    body.AppendLine("Review comments: " + reviewNotes.Trim());
                body.AppendLine();
                body.AppendLine(status == "Submitted"
                    ? "The request has been sent to the DocFlexly administrator for review."
                    : "Sign in to DocFlexly to view your enterprise departments and request status.");
                body.AppendLine();
                body.AppendLine("Regards,");
                body.AppendLine("DocFlexly Team");

                var allSent = true;
                foreach (var recipient in recipients)
                {
                    var sent = await SendEmailAsync(recipient, subject, body.ToString());
                    allSent = allSent && sent;
                }
                return allSent;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to prepare department-request email notifications for request {RequestId}.", request.Id);
                return false;
            }
        }

        private async Task<bool> SendOtpEmail(string email, string code)
        {
            var body = "Your DocFlexly email verification code is " + code +
                       ". It expires in 10 minutes. If you did not request this code, ignore this email.";
            return await SendEmailAsync(email, "Your DocFlexly verification code", body);
        }

        private async Task<bool> SendActivationEmail(string email, string token)
        {
            var baseUrl = (_config["Email:FrontendBaseUrl"] ?? "https://docflexly.com").TrimEnd('/');
            var link = baseUrl + "/activate-account?token=" + Uri.EscapeDataString(token);
            var body = "Your enterprise has been approved. Set your DocFlexly password using this secure link (valid for 24 hours):\r\n" + link;
            return await SendEmailAsync(email, "Activate your DocFlexly account", body);
        }

        private async Task<bool> SendEmailAsync(string recipient, string subject, string body)
        {
            var host = _config["Email:SmtpHost"];
            var from = _config["Email:From"];
            var username = _config["Email:Username"];
            var password = _config["Email:Password"];
            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from) ||
                string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password) ||
                !int.TryParse(_config["Email:SmtpPort"], out var port))
            {
                _logger.LogError("Email delivery is not configured. Set Email:SmtpHost, SmtpPort, From, Username and Password.");
                return false;
            }

            var message = new MimeMessage();
            message.From.Add(new MailboxAddress("DocFlexly", from));
            message.To.Add(MailboxAddress.Parse(recipient));
            message.Subject = subject;
            message.Body = new TextPart("plain") { Text = body };

            try
            {
                // GoDaddy Professional Email (Titan): implicit TLS on port 465.
                using (var smtp = new MailKit.Net.Smtp.SmtpClient())
                {
                    smtp.Timeout = 20000;
                    await smtp.ConnectAsync(host, port, SecureSocketOptions.SslOnConnect);
                    await smtp.AuthenticateAsync(username, password);
                    await smtp.SendAsync(message);
                    await smtp.DisconnectAsync(true);
                }
                _logger.LogInformation("DocFlexly email sent to {Email}. Subject: {Subject}", recipient, subject);
                return true;
            }
            catch (MailKit.Security.AuthenticationException ex)
            {
                _logger.LogError(ex, "SMTP authentication failed for sender {Sender}. Verify the GoDaddy mailbox credentials.", from);
                return false;
            }
            catch (MailKit.Net.Smtp.SmtpCommandException ex)
            {
                _logger.LogError(ex, "SMTP server rejected email. StatusCode: {StatusCode}; ErrorCode: {ErrorCode}", ex.StatusCode, ex.ErrorCode);
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "GoDaddy SMTP delivery failed. Host: {Host}; Port: {Port}; Sender: {Sender}", host, port, from);
                return false;
            }
        }

        private static bool IsValidIndianPinCode(string value)
        {
            var pin = (value ?? string.Empty).Trim();
            return System.Text.RegularExpressions.Regex.IsMatch(pin, @"^[1-9][0-9]{5}$");
        }
        private static bool IsValidIndianMobile(string value)
        {
            var digits = new string((value ?? "").Where(char.IsDigit).ToArray());
            return digits.Length == 10 && digits[0] >= '6' && digits[0] <= '9';
        }
        private static string NormalizePhone(string value) { var digits = new string((value ?? "").Where(char.IsDigit).ToArray()); return string.IsNullOrWhiteSpace(digits) ? "0" : digits; }
        private static string CreateToken() { var bytes = new byte[32]; using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes); return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        private static string Sha256(string value) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant(); }
        private static string HmacHex(string secret, string data) { using (var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret))) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(data))).Replace("-", "").ToLowerInvariant(); }
        private static bool FixedEquals(string a, string b) { if (a == null || b == null || a.Length != b.Length) return false; var diff = 0; for (var i = 0; i < a.Length; i++) diff |= char.ToLowerInvariant(a[i]) ^ char.ToLowerInvariant(b[i]); return diff == 0; }
    }
    public class PlanDefinition { public string code { get; set; } public string name { get; set; } public int storageGb { get; set; } public int storageMb { get; set; } public long amountPaise { get; set; } public string currency { get; set; } }
    public class EmailRequest { public string Email { get; set; } }
    public class CreateOrderRequest { public string Email { get; set; } public string PlanCode { get; set; } }
    public class VerifyEmailOtpRequest { public string Email { get; set; } public string Code { get; set; } }
    public class VerifyPaymentRequest { public long SubscriptionId { get; set; } public string PaymentId { get; set; } public string Signature { get; set; } }
    public class ResumePaidSubscriptionRequest { public string Email { get; set; } }
    public class EnterpriseRequestInput { public long SubscriptionId { get; set; } public string EnterpriseName { get; set; } public string AddressLine1 { get; set; } public string City { get; set; } public string State { get; set; } public string Zip { get; set; } public string Phone { get; set; } }
    public class DepartmentRequestInput { public long EnterpriseId { get; set; } public string DepartmentName { get; set; } public string DepartmentColor { get; set; } }
    public class ActivateAccountInput { public string Token { get; set; } public string Password { get; set; } }
    public class ReviewInput { public string Notes { get; set; } }
}
