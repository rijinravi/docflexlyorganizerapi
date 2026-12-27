using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using EnterpriseContentOrganizerAPI.Service;
using EnterpriseContentOrganizerAPI.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Controllers
{
    public class LoginAccountController : Controller
    {
        private readonly ILoginaccountService _LoginaccountService;      
        private readonly DataDbContext _DbContext;
        private readonly IConfiguration _configuration;
        private readonly IPasswordHasher<LoginAccount> _passwordHasher;
        private readonly ILogger<LoginAccountController> _logger;

        public LoginAccountController(IConfiguration configuration, ILoginaccountService LoginaccountService,
            DataDbContext DbContext, IPasswordHasher<LoginAccount> passwordHasher,
            ILogger<LoginAccountController> logger)
        {
            _configuration = configuration;
            _LoginaccountService = LoginaccountService;
            _DbContext = DbContext;
            _passwordHasher = passwordHasher;
            _logger = logger;
        }

        [AllowAnonymous]
        [HttpGet]
        [Route("Loginaccount/IsAlive")]
        public string IsAlive()
        {
            return "Loginaccount Controller is up and Running";
        }

        [AllowAnonymous]
        [HttpPost]
        [Route("Loginaccount/Authenticate")]
        public async Task<IActionResult> Login([FromBody] LoginAccount model)
        {
            if (model == null || string.IsNullOrWhiteSpace(model.Username) ||
                string.IsNullOrEmpty(model.Password))
            {
                return Unauthorized(new[] { "Grant Permission failure", "The user name or password is incorrect" });
            }

            try
            {
                // Normalize accidental leading/trailing spaces in the login name.
                var username = model.Username.Trim();

                // A customer cannot authenticate until Super Admin approves the
                // enterprise request and the activation process is completed.
                // Return a clear onboarding status instead of the generic
                // invalid-credentials message while the request is Pending.
                var enterpriseApprovalPending = await _DbContext.EnterpriseCreationRequests
                    .AnyAsync(x => x.Email.ToLower() == username.ToLower() && x.Status == "Pending");

                if (enterpriseApprovalPending)
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        code = "enterprise_pending",
                        status = "Pending",
                        message = "Your enterprise registration is awaiting administrator approval. You will receive an email when your request has been reviewed. You can sign in after approval and account activation."
                    });
                }

                var login = await _LoginaccountService.Getlogindata(username, model.Password);


                if (login == null)
                    return Unauthorized(new[] { "Grant Permission failure", "The user name or password is incorrect" });

                if (login.IsActive != true)
                    return Unauthorized(new[] { "Grant Permission failure", "You don't have active login in the system" });

                // DocFlexly subscription enforcement. Only Product Admin / Super Admin
                // accounts bypass customer subscription checks. IsSpecialUser is a legacy
                // flag and must not grant a subscription bypass.
                var subscriptionAccess = "Full";
                string subscriptionMessage = null;

                if (login.IsSuperAdmin != true)
                {
                    var enterpriseIds = await _DbContext.LoginAccountEnterPrise
                        .Where(x => x.LoginAccountID == login.LoginAccountID && x.IsActive == true)
                        .Select(x => x.EnterPriseID)
                        .ToListAsync();

                    var subscription = await _DbContext.CustomerSubscriptions
                        .Where(x => x.EnterpriseId.HasValue && enterpriseIds.Contains(x.EnterpriseId.Value)
                            && x.Status == "Active")
                        .OrderByDescending(x => x.PaidUtc)
                        .FirstOrDefaultAsync();

                    if (subscription == null || !subscription.PeriodEndUtc.HasValue)
                        return StatusCode(StatusCodes.Status402PaymentRequired, new
                        {
                            code = "subscription_required",
                            message = "Your organization does not have a valid active DocFlexly subscription. Please contact your administrator or renew your plan."
                        });

                    var nowUtc = DateTime.UtcNow;
                    var graceEndUtc = subscription.PeriodEndUtc.Value.AddDays(7);
                    if (nowUtc >= graceEndUtc)
                        return StatusCode(StatusCodes.Status402PaymentRequired, new
                        {
                            code = "subscription_expired",
                            message = "Your DocFlexly subscription and 7-day grace period have expired. Renew your plan to sign in again."
                        });

                    // During the 7-day grace period, sign-in and read access remain
                    // available, but document mutations are rejected by the file APIs.
                    if (nowUtc >= subscription.PeriodEndUtc.Value)
                    {
                        subscriptionAccess = "ReadOnlyGrace";
                        subscriptionMessage = "Your subscription has expired. You can view and download documents during the 7-day read-only grace period, but uploads, edits and deletions are disabled. Please renew your subscription.";
                    }
                }

                var authClaims = new List<Claim>
                {
                    new Claim(ClaimTypes.Name, login.Username),
                    new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
                };

                var secret = _configuration["JWT:Secret"];
                if (string.IsNullOrWhiteSpace(secret))
                {
                    _logger.LogError("JWT:Secret is not configured.");
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        new { message = "Authentication is temporarily unavailable." });
                }

                var authSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
                var token = new JwtSecurityToken(
                    issuer: _configuration["JWT:ValidIssuer"],
                    audience: _configuration["JWT:ValidAudience"],
                    expires: DateTime.UtcNow.AddHours(3),
                    claims: authClaims,
                    signingCredentials: new SigningCredentials(authSigningKey, SecurityAlgorithms.HmacSha256));

                return Ok(new
                {
                    token = new JwtSecurityTokenHandler().WriteToken(token),
                    expiration = token.ValidTo,
                    username = login.Username,
                    userid = login.LoginAccountID,
                    isSpecialUser = login.IsSpecialUser ?? false,
                    isSuperAdmin = login.IsSuperAdmin ?? false,
                    subscriptionAccess = subscriptionAccess,
                    subscriptionMessage = subscriptionMessage
                });
            }
            catch (Exception ex)
            {
                // Never log the submitted password or the stored password hash.
                // A stopped/unreachable SQL Server is an infrastructure outage,
                // not an invalid-credentials response.
                if (IsDatabaseConnectivityFailure(ex))
                {
                    _logger.LogError(ex,
                        "Database connectivity failure while authenticating login account {Username}.",
                        model.Username.Trim());

                    return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                    {
                        code = "service_unavailable",
                        message = "DocFlexly is temporarily unavailable due to a database connectivity issue. Please try again later."
                    });
                }

                _logger.LogError(ex, "Unexpected error while authenticating login account {Username}.",
                    model.Username.Trim());
                return StatusCode(StatusCodes.Status500InternalServerError,
                    new
                    {
                        code = "authentication_error",
                        message = "We couldn't complete your sign-in right now. Please try again later."
                    });
            }
        }

        private static bool IsDatabaseConnectivityFailure(Exception exception)
        {
            // SQL client exceptions derive from DbException. EF Core may wrap the
            // provider exception, so inspect the complete inner-exception chain.
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is DbException || current is TimeoutException)
                    return true;
            }

            return false;
        }

        [Authorize]
        [HttpPost]
        [Route("Loginaccount/ChangePassword")]
        public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest model)
        {
            if (model == null || string.IsNullOrWhiteSpace(model.CurrentPassword) ||
                string.IsNullOrWhiteSpace(model.NewPassword))
                return BadRequest(new { message = "Current and new passwords are required." });
            if (!PasswordPolicy.IsValid(model.NewPassword))
                return BadRequest(new { message = PasswordPolicy.RequirementMessage });
            if (!string.Equals(model.NewPassword, model.ConfirmPassword, StringComparison.Ordinal))
                return BadRequest(new { message = "New password and confirm password do not match." });

            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(username)) return Unauthorized();

            // This also upgrades a legacy plaintext password to a hash after validating it.
            var verified = await _LoginaccountService.Getlogindata(username, model.CurrentPassword);
            if (verified == null) return BadRequest(new { message = "Current password is incorrect." });

            var account = await _DbContext.loginAccount.FirstOrDefaultAsync(x => x.LoginAccountID == verified.LoginAccountID);
            if (account == null || account.IsActive != true) return Unauthorized();

            account.Password = _passwordHasher.HashPassword(account, model.NewPassword);
            await _DbContext.SaveChangesAsync();
            return Ok(new { message = "Password changed successfully." });
        }

        [Authorize]
        [HttpGet]
        [Route("Loginaccount/GetLogininfo/{loginId}")] 
        public async Task<IActionResult> GetLogininfo(long loginId)
        {
            try
            {
                var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
                if (string.IsNullOrWhiteSpace(username)) return Unauthorized();

                var currentAccount = await _DbContext.loginAccount.FirstOrDefaultAsync(x =>
                    x.Username == username && x.IsActive == true);
                if (currentAccount == null) return Unauthorized();

                if (currentAccount.LoginAccountID != loginId && currentAccount.IsSuperAdmin != true)
                    return Forbid();

                var login = await _LoginaccountService.Getlogindata(loginId);
                if (login == null) return NotFound();
                return Ok(new {
                    login.LoginAccountID, login.Username, login.EmailAddress,
                    login.DisplayName, login.MobileNumber, login.IsActive, login.IsSpecialUser, login.IsSuperAdmin, login.CreatedDate
                });
            }
            catch (Exception ex)
            {

                throw new ApplicationException("Error occured while retrieving Login Information." + ex.ToString());
            }
        }


        [Authorize]
        [HttpPost]
        [Route("Loginaccount/CreateLoginuser")]
        public async Task<IActionResult> CreateLoginuser([FromBody] LoginAccount model)
        {
            try
            {
                if (model == null || string.IsNullOrWhiteSpace(model.Username) ||
                    string.IsNullOrWhiteSpace(model.Password))
                    return BadRequest(new { message = "Username and password are required." });
                if (!PasswordPolicy.IsValid(model.Password))
                    return BadRequest(new { message = PasswordPolicy.RequirementMessage });
                if (!string.Equals(model.Password, model.ConfirmPassword, StringComparison.Ordinal))
                    return BadRequest(new { message = "Password and confirm password do not match." });

                var currentUsername = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
                var isAdministrator = !string.IsNullOrWhiteSpace(currentUsername) &&
                    await _DbContext.loginAccount.AnyAsync(x => x.Username == currentUsername &&
                        x.IsActive == true && x.IsSuperAdmin == true);
                if (!isAdministrator) return StatusCode(StatusCodes.Status403Forbidden,
                    new { message = "Super Admin permission is required." });

                model.Username = model.Username.Trim();
                model.EmailAddress = string.IsNullOrWhiteSpace(model.EmailAddress)
                    ? model.Username.ToLowerInvariant()
                    : model.EmailAddress.Trim().ToLowerInvariant();
                var emailIdentifiers = new[] { model.Username.ToLowerInvariant(), model.EmailAddress }
                    .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray();

                var emailAlreadyUsed = await _DbContext.loginAccount.AnyAsync(x =>
                    (x.Username != null && emailIdentifiers.Contains(x.Username.ToLower())) ||
                    (x.EmailAddress != null && emailIdentifiers.Contains(x.EmailAddress.ToLower())));
                if (emailAlreadyUsed)
                    return Conflict(new { code = "EMAIL_ALREADY_REGISTERED", message = "This email address or username is already registered with DocFlexly. Please use another email address." });

                var normalizedPhone = new string((model.MobileNumber ?? string.Empty).Where(char.IsDigit).ToArray());
                if (!string.IsNullOrWhiteSpace(model.MobileNumber) &&
                    !(normalizedPhone.Length == 10 && normalizedPhone[0] >= '6' && normalizedPhone[0] <= '9'))
                    return BadRequest(new { code = "INVALID_MOBILE_NUMBER", message = "Enter a valid 10-digit Indian mobile number starting with 6, 7, 8 or 9, or leave it blank." });
                if (!string.IsNullOrWhiteSpace(normalizedPhone) && normalizedPhone != "0" &&
                    long.TryParse(normalizedPhone, out var phoneNumber))
                {
                    var phoneAlreadyUsed = await _DbContext.loginAccount.AnyAsync(x =>
                        x.MobileNumber != null && x.MobileNumber == normalizedPhone);
                    if (phoneAlreadyUsed)
                        return Conflict(new { code = "MOBILE_ALREADY_REGISTERED", message = "This mobile number is already registered with DocFlexly. Please use another mobile number." });
                    model.MobileNumber = phoneNumber.ToString();
                }

                var loginuser = await _LoginaccountService.CreateLoginuser(model);
                return Ok(loginuser);
            }
            catch (Exception ex)
            {

                throw new ApplicationException("Error occured while creating Login User." + ex.ToString());
            }
        }

    }

    public class ChangePasswordRequest
    {
        public string CurrentPassword { get; set; }
        public string NewPassword { get; set; }
        public string ConfirmPassword { get; set; }
    }
}
