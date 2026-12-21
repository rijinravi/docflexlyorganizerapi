using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using EnterpriseContentOrganizerAPI.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Controllers
{
    public class EnterpriseController : Controller
    {
        private readonly IEnterpriseService _enterpriseService;
        private readonly DataDbContext _DbContext;
        private readonly IConfiguration _configuration;

        public EnterpriseController(IConfiguration configuration, IEnterpriseService EnterpriseService, DataDbContext DbContext)
        {
            _configuration = configuration;
            _enterpriseService = EnterpriseService;
            _DbContext = DbContext;
        }

        private async Task<LoginAccount> GetCurrentAccount()
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(username)) return null;
            return await _DbContext.loginAccount.FirstOrDefaultAsync(x =>
                x.Username == username && x.IsActive == true);
        }

        private async Task<bool> HasValidSubscription(long enterpriseId)
        {
            var nowUtc = DateTime.UtcNow;
            return await _DbContext.CustomerSubscriptions.AnyAsync(x =>
                x.EnterpriseId == enterpriseId &&
                x.Status == "Active" &&
                x.PeriodEndUtc.HasValue &&
                nowUtc < x.PeriodEndUtc.Value.AddDays(7));
        }

        private IActionResult SubscriptionExpiredResult()
        {
            return StatusCode(StatusCodes.Status402PaymentRequired, new
            {
                code = "subscription_expired",
                message = "Your DocFlexly subscription and 7-day read-only grace period have expired. Please renew your plan."
            });
        }

        [Authorize]
        [HttpGet]
        [Route("GetEnterPriseData/{enterPriseID}")]
        public async Task<IActionResult> GetEnterPriseData(long enterPriseID)
        {
            try
            {
                var account = await GetCurrentAccount();
                if (account == null) return Unauthorized();

                if (account.IsSuperAdmin != true)
                {
                    var isLinked = await _DbContext.LoginAccountEnterPrise.AnyAsync(x =>
                        x.LoginAccountID == account.LoginAccountID &&
                        x.EnterPriseID == enterPriseID && x.IsActive == true);
                    if (!isLinked) return Forbid();

                    if (!await HasValidSubscription(enterPriseID))
                        return SubscriptionExpiredResult();
                }

                var enterprise = await _enterpriseService.GetEnterPriseData(enterPriseID);
                if (enterprise == null) return NotFound();
                return Ok(enterprise);
            }
            catch (Exception ex)
            {
                throw new ApplicationException("Error occurred while retrieving GetEnterPriseData Information.", ex);
            }
        }

        [Authorize]
        [HttpGet]
        [Route("GetEnterPriseDataList")]
        public async Task<IActionResult> GetEnterPriseDataList()
        {
            try
            {
                var account = await GetCurrentAccount();
                if (account == null) return Unauthorized();

                // Product Admin can see all enterprises. Normal users see only enterprises
                // explicitly linked to their account and with a current subscription or
                // within the seven-day read-only grace period.
                if (account.IsSuperAdmin == true)
                {
                    var allEnterprises = await _enterpriseService.GetEnterPriseDataList();
                    return Ok(allEnterprises);
                }

                var linkedEnterpriseIds = await _DbContext.LoginAccountEnterPrise
                    .Where(x => x.LoginAccountID == account.LoginAccountID && x.IsActive == true)
                    .Select(x => x.EnterPriseID)
                    .Distinct()
                    .ToListAsync();

                if (linkedEnterpriseIds.Count == 0)
                    return Ok(Enumerable.Empty<EnterPrise>());

                var nowUtc = DateTime.UtcNow;
                var entitledEnterpriseIds = await _DbContext.CustomerSubscriptions
                    .Where(x => x.EnterpriseId.HasValue &&
                        linkedEnterpriseIds.Contains(x.EnterpriseId.Value) &&
                        x.Status == "Active" &&
                        x.PeriodEndUtc.HasValue &&
                        nowUtc < x.PeriodEndUtc.Value.AddDays(7))
                    .Select(x => x.EnterpriseId.Value)
                    .Distinct()
                    .ToListAsync();

                if (entitledEnterpriseIds.Count == 0)
                    return SubscriptionExpiredResult();

                var enterprises = await _enterpriseService.GetEnterPriseDataList();
                var visibleEnterprises = enterprises
                    .Where(x => entitledEnterpriseIds.Contains(x.EnterPriseID))
                    .ToList();

                return Ok(visibleEnterprises);
            }
            catch (Exception ex)
            {
                throw new ApplicationException("Error occurred while retrieving GetEnterPriseDataList.", ex);
            }
        }

        private async Task<bool> IsSuperAdmin()
        {
            var account = await GetCurrentAccount();
            return account?.IsSuperAdmin == true;
        }

        [Authorize]
        [HttpPost]
        [Route("CreateEnterPrise")]
        public async Task<IActionResult> CreateEnterPrise([FromBody] EnterPrise model)
        {
            try
            {
                if (!await IsSuperAdmin()) return Forbid();
                if (model == null) return BadRequest("Enterprise details are required.");
                model.EnterpriseName = model.EnterpriseName.Trim();
                model.EmailAddress = string.IsNullOrWhiteSpace(model.EmailAddress) ? null : model.EmailAddress.Trim();
                if (!string.IsNullOrWhiteSpace(model.EmailAddress) &&
                    await _DbContext.EnterPrise.AnyAsync(x => x.EmailAddress != null &&
                        x.EmailAddress.Trim().ToLower() == model.EmailAddress.ToLower() &&
                        x.EnterpriseName.Trim().ToLower() == model.EnterpriseName.ToLower()))
                    return Conflict(new { code = "DUPLICATE_ENTERPRISE_NAME", message = "An enterprise with this name already exists for this customer." });

                var existing = await _enterpriseService.GetEnterPriseData(model.EnterPriseID);
                if (existing != null)
                    return StatusCode(StatusCodes.Status200OK, new[] { "CreateEnterPrise", "The enterprise already exists" });

                var created = await _enterpriseService.CreateEnterPrise(model);
                return Ok(created);
            }
            catch (Exception ex)
            {
                throw new ApplicationException("Error occurred while creating enterprise.", ex);
            }
        }
    }
}
